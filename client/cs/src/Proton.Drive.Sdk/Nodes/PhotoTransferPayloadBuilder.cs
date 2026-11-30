using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Cryptography;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Re-encrypts photos (and their related photos) for a target node's keys.
/// Mirroring the JS <c>PhotoTransferPayloadBuilder</c>.
/// </summary>
internal static class PhotoTransferPayloadBuilder
{
    public static async ValueTask<PhotoPayloadBuildResult> BuildPayloadsAsync(
        ProtonDriveClient client,
        IReadOnlyList<PhotoPayloadItem> items,
        NodeUid targetNodeUid,
        NodeCreationSecrets targetSecrets,
        AddressId signingAddressId,
        string signingEmailAddress,
        CancellationToken cancellationToken)
    {
        var payloads = new List<TransferEncryptedPhotoPayload>();
        var errors = new Dictionary<NodeUid, Exception>();

        // Batch-load the main photos, then resolve each once and gather the related UIDs to load next.
        var mainMetadata = await LoadMetadataAsync(client, items.Select(item => item.PhotoNodeUid), cancellationToken).ConfigureAwait(false);

        var resolvedItems = new List<(PhotoPayloadItem Item, NodeMetadata Metadata, IReadOnlyList<NodeUid> RelatedNodeUids)>();
        var relatedUids = new HashSet<NodeUid>();

        foreach (var item in items)
        {
            if (!mainMetadata.TryGetValue(item.PhotoNodeUid, out var metadataResult))
            {
                errors[item.PhotoNodeUid] = new NodeNotFoundException(item.PhotoNodeUid);
                continue;
            }

            if (!metadataResult.TryGetValueElseError(out var metadata, out var loadError))
            {
                errors[item.PhotoNodeUid] = loadError;
                continue;
            }

            if (metadata.ParentUid == targetNodeUid)
            {
                errors[item.PhotoNodeUid] = new PhotoAlreadyInTargetException(item.PhotoNodeUid);
                continue;
            }

            var relatedNodeUids = GetRelatedNodeUids(metadata).Concat(item.AdditionalRelatedPhotoNodeUids).Distinct().ToList();
            foreach (var relatedNodeUid in relatedNodeUids)
            {
                relatedUids.Add(relatedNodeUid);
            }

            resolvedItems.Add((item, metadata, relatedNodeUids));
        }

        var relatedMetadata = await LoadMetadataAsync(client, relatedUids, cancellationToken).ConfigureAwait(false);

        // Re-encrypt sequentially, one photo after the other.
        foreach (var (item, metadata, relatedNodeUids) in resolvedItems)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var mainPayload = await EncryptPhotoAsync(
                    client,
                    item.PhotoNodeUid,
                    metadata,
                    targetSecrets,
                    signingAddressId,
                    signingEmailAddress,
                    cancellationToken).ConfigureAwait(false);

                var relatedPayloads = new List<TransferEncryptedPhotoPayload>();
                foreach (var relatedNodeUid in relatedNodeUids)
                {
                    // Missing or failed-to-load related photos are skipped.
                    if (relatedMetadata.TryGetValue(relatedNodeUid, out var relatedResult)
                        && relatedResult.TryGetValueElseError(out var relatedNodeMetadata, out _))
                    {
                        relatedPayloads.Add(await EncryptPhotoAsync(
                            client,
                            relatedNodeUid,
                            relatedNodeMetadata,
                            targetSecrets,
                            signingAddressId,
                            signingEmailAddress,
                            cancellationToken).ConfigureAwait(false));
                    }
                }

                payloads.Add(relatedPayloads.Count == 0 ? mainPayload : mainPayload with { RelatedPhotos = relatedPayloads });
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                errors[item.PhotoNodeUid] = e;
            }
        }

        return new PhotoPayloadBuildResult(payloads, errors);
    }

    private static async ValueTask<TransferEncryptedPhotoPayload> EncryptPhotoAsync(
        ProtonDriveClient client,
        NodeUid photoNodeUid,
        NodeMetadata metadata,
        NodeCreationSecrets targetSecrets,
        AddressId signingAddressId,
        string signingEmailAddress,
        CancellationToken cancellationToken)
    {
        if (!metadata.TryGetFileElseFolder(out var fileNode, out var fileSecrets, out _, out _))
        {
            throw new InvalidOperationException($"Node {photoNodeUid} is not a photo");
        }

        var name = metadata.Node.Name.GetValueOrThrow();

        var contentDigest = fileNode.ActiveRevision.ClaimedDigests.Sha1
            ?? throw new InvalidOperationException($"Cannot build photo payload without a content hash for {photoNodeUid}");

        var transferSecrets = client.Cryptography.Photo.GetPhotoTransferSecretsOrThrow(fileSecrets, photoNodeUid);

        // Never disposed: the account client owns the key.
        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(signingAddressId, cancellationToken).ConfigureAwait(false);

        var transferPayload = client.Cryptography.Photo.PreparePhotoTransfer(
            signingKey,
            targetSecrets,
            transferSecrets,
            NodeNameEncoding.GetBytes(name),
            contentDigest);

        return new TransferEncryptedPhotoPayload
        {
            NodeUid = photoNodeUid,
            ContentHash = transferPayload.ContentHash,
            NameHashDigest = transferPayload.NameHashDigest,
            OriginalNameHashDigest = metadata.NameHashDigest,
            Name = transferPayload.Name,
            NameSignatureEmailAddress = signingEmailAddress,
            Passphrase = transferPayload.Passphrase,

            // The server rejects these fields unless the node is anonymous, so the photos cryptography only signs in that case.
            PassphraseSignature = transferPayload.PassphraseSignature,
            SignatureEmailAddress = transferPayload.PassphraseSignature is not null ? signingEmailAddress : null,
            RelatedPhotos = [],
        };
    }

    private static IReadOnlyList<NodeUid> GetRelatedNodeUids(NodeMetadata metadata)
    {
        return metadata.TryGetFileElseFolder(out var fileNode, out _, out _, out _) && fileNode is PhotoNode photoNode
            ? photoNode.RelatedPhotoUids
            : [];
    }

    /// <summary>
    /// Batch-loads metadata grouped by volume. Each UID resolves to its metadata or its volume's load error, or is
    /// absent when the server didn't return it; one volume's failure doesn't abort the others.
    /// </summary>
    private static async ValueTask<IReadOnlyDictionary<NodeUid, Result<NodeMetadata, Exception>>> LoadMetadataAsync(
        ProtonDriveClient client,
        IEnumerable<NodeUid> nodeUids,
        CancellationToken cancellationToken)
    {
        var resultsByUid = new Dictionary<NodeUid, Result<NodeMetadata, Exception>>();

        foreach (var volumeGroup in nodeUids.Distinct().GroupBy(uid => uid.VolumeId))
        {
            var nodeMetadataResults = client.NodeProvider.EnumerateNodeMetadataAsync(
                volumeGroup.Key,
                volumeGroup.Select(uid => (uid, uid.LinkId)),
                cancellationToken);

            await foreach (var (uid, result) in nodeMetadataResults.ConfigureAwait(false))
            {
                resultsByUid[uid] = result;
            }
        }

        return resultsByUid;
    }

    /// <summary>A photo to build a payload for, plus related photo UIDs to include beyond the ones it already declares.</summary>
    public readonly record struct PhotoPayloadItem(NodeUid PhotoNodeUid, IReadOnlyList<NodeUid> AdditionalRelatedPhotoNodeUids);

    public readonly record struct PhotoPayloadBuildResult(
        IReadOnlyList<TransferEncryptedPhotoPayload> Payloads,
        IReadOnlyDictionary<NodeUid, Exception> Errors);
}
