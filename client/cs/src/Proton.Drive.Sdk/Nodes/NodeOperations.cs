using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Shares;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes;

internal static class NodeOperations
{
    private const int MaximumBatchSize = 150;
    private const int MaxNodeNameLength = 255;

    public static async ValueTask<FolderNode> GetOrCreateMyFilesFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var existingFolder = await TryGetExistingMyFilesFolderAsync(client, cancellationToken).ConfigureAwait(false);

        return existingFolder ?? await CreateMyFilesFolderAsync(client, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<FolderNode?> TryGetExistingMyFilesFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        try
        {
            return await GetFreshExistingMyFilesFolderAsync(client, cancellationToken).ConfigureAwait(false);
        }
        catch (ProtonApiException e) when (e.Code is DriveApiResponseCodes.DoesNotExist)
        {
            await client.Cache.SetMainVolumeIdAsync(null, cancellationToken).AsTask().ConfigureAwait(false);
            return null;
        }
    }

    public static async ValueTask<NodeMetadata> GetNodeMetadataAsync(ProtonDriveClient client, NodeUid uid, CancellationToken cancellationToken)
    {
        var metadataOrNone = await EnumerateNodeMetadataAsync(client, uid.VolumeId, [uid.LinkId], cancellationToken)
            .Select(Option<NodeMetadata>.Some)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        return metadataOrNone.TryGetValue(out var metadata) ? metadata : throw new NodeNotFoundException(uid);
    }

    public static async ValueTask<FileOrFolderSecrets> GetSecretsAsync(ProtonDriveClient client, NodeUid uid, CancellationToken cancellationToken)
    {
        var secrets = await EnumerateNodeSecretsAsync(client, uid.VolumeId, [uid.LinkId], cancellationToken)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        return secrets ?? throw new NodeNotFoundException(uid);
    }

    public static ValueTask<Node?> TryGetNodeAsync(
        ProtonDriveClient client,
        NodeUid uid,
        CancellationToken cancellationToken)
    {
        return client.NodeProvider
            .EnumerateNodeMetadataAsync(uid.VolumeId, [uid.LinkId], cancellationToken)
            .Select(x =>
            {
                if (!x.Result.TryGetValueElseError(out var metadata, out var exception))
                {
                    if (exception is not NodeNotFoundException)
                    {
                        ExceptionDispatchInfo.Throw(exception);
                    }

                    return null;
                }

                return metadata.Node;
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public static IAsyncEnumerable<Node> EnumerateNodesAsync(
        ProtonDriveClient client,
        IAsyncEnumerable<NodeUid> nodeUids,
        CancellationToken cancellationToken = default)
    {
        // TODO: replace grouping with something that does not require enumerating everything first
        return nodeUids.GroupBy(uid => uid.VolumeId, uid => uid.LinkId)
            .SelectMany(linkGroup => EnumerateNodeMetadataAsync(client, linkGroup.Key, linkGroup, cancellationToken))
            .Select(metadata => metadata.Node);
    }

    public static async IAsyncEnumerable<NodeMetadata> EnumerateNodeMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        IEnumerable<LinkId> linkIds,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var (_, result) in client.NodeProvider.EnumerateNodeMetadataAsync(volumeId, linkIds, cancellationToken).ConfigureAwait(false))
        {
            if (!result.TryGetValueElseError(out var nodeMetadata, out var error))
            {
                // TODO: explicitly return missing nodes instead of skipping them
                if (error is NodeNotFoundException)
                {
                    continue;
                }

                ExceptionDispatchInfo.Throw(error);
            }

            yield return nodeMetadata;
        }
    }

    public static async IAsyncEnumerable<FileOrFolderSecrets> EnumerateNodeSecretsAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        IEnumerable<LinkId> linkIds,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var (_, result) in client.NodeProvider.EnumerateNodeSecretsAsync(volumeId, linkIds, cancellationToken).ConfigureAwait(false))
        {
            if (!result.TryGetValueElseError(out var secrets, out var error))
            {
                // TODO: explicitly return missing nodes instead of skipping them
                if (error is NodeNotFoundException)
                {
                    continue;
                }

                ExceptionDispatchInfo.Throw(error);
            }

            yield return secrets;
        }
    }

    public static async ValueTask<IReadOnlyDictionary<NodeUid, Result<Exception>>> DeleteDraftAsync(
        ProtonDriveClient client,
        IEnumerable<NodeUid> uids,
        CancellationToken cancellationToken)
    {
        var uidsByVolumeId = uids.GroupBy(x => x.VolumeId);

        var results = new ConcurrentDictionary<NodeUid, Result<Exception>>();

        var tasks = uidsByVolumeId.Select(async uidGroup =>
        {
            foreach (var batch in uidGroup.Select(x => x.LinkId).Chunk(MaximumBatchSize))
            {
                var request = new MultipleLinksNullaryRequest { LinkIds = batch };

                var aggregateResponse = await client.Api.Links.DeleteMultipleAsync(uidGroup.Key, request.LinkIds, cancellationToken).ConfigureAwait(false);

                foreach (var (linkId, response) in aggregateResponse.Responses)
                {
                    var uid = new NodeUid(uidGroup.Key, linkId);

                    var result = response.IsSuccess ? Result<Exception>.Success : new ProtonApiException(response);

                    results.TryAdd(uid, result);
                }
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return results;
    }

    public static async IAsyncEnumerable<NodeActionResult> TrashAsync(
        ProtonDriveClient client,
        IEnumerable<NodeUid> uids,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var uidGroup in uids.GroupBy(x => x.VolumeId))
        {
            foreach (var batch in uidGroup.Select(x => x.LinkId).Chunk(MaximumBatchSize))
            {
                var request = new MultipleLinksNullaryRequest { LinkIds = batch };

                var aggregateResponse = await client.Api.Trash.TrashMultipleAsync(uidGroup.Key, request, cancellationToken).ConfigureAwait(false);

                foreach (var (linkId, response) in aggregateResponse.Responses)
                {
                    var uid = new NodeUid(uidGroup.Key, linkId);

                    var result = response.IsSuccess ? Result<Exception>.Success : new ProtonApiException(response);

                    yield return new NodeActionResult(uid, result);
                }
            }
        }
    }

    public static async IAsyncEnumerable<NodeActionResult> DeleteFromTrashAsync(
        ProtonDriveClient client,
        IEnumerable<NodeUid> uids,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var uidGroup in uids.GroupBy(x => x.VolumeId))
        {
            foreach (var batch in uidGroup.Select(x => x.LinkId).Chunk(MaximumBatchSize))
            {
                var request = new MultipleLinksNullaryRequest { LinkIds = batch };

                var aggregateResponse = await client.Api.Trash.DeleteMultipleAsync(uidGroup.Key, request, cancellationToken).ConfigureAwait(false);

                foreach (var (linkId, response) in aggregateResponse.Responses)
                {
                    var uid = new NodeUid(uidGroup.Key, linkId);

                    var result = response.IsSuccess ? Result<Exception>.Success : new ProtonApiException(response);

                    yield return new NodeActionResult(uid, result);
                }
            }
        }
    }

    public static async IAsyncEnumerable<NodeActionResult> RestoreFromTrashAsync(
        ProtonDriveClient client,
        IEnumerable<NodeUid> uids,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var uidGroup in uids.GroupBy(x => x.VolumeId))
        {
            foreach (var batch in uidGroup.Select(x => x.LinkId).Chunk(MaximumBatchSize))
            {
                var request = new MultipleLinksNullaryRequest { LinkIds = batch };

                var aggregateResponse = await client.Api.Trash.RestoreMultipleAsync(uidGroup.Key, request, cancellationToken).ConfigureAwait(false);

                foreach (var (linkId, response) in aggregateResponse.Responses)
                {
                    var uid = new NodeUid(uidGroup.Key, linkId);

                    var result = response.IsSuccess ? Result<Exception>.Success : new ProtonApiException(response);

                    // FIXME: update local state after restore
                    yield return new NodeActionResult(uid, result);
                }
            }
        }
    }

    public static async ValueTask<string> GetAvailableNameAsync(
        ProtonDriveClient client,
        NodeUid parentUid,
        string name,
        AvailableNameTarget target,
        CancellationToken cancellationToken)
    {
        const int batchSize = 10;

        var alternateNames = target switch
        {
            AvailableNameTarget.File => client.GetAlternateFileNames.Invoke(name),
            AvailableNameTarget.Folder => client.GetAlternateFolderNames.Invoke(name),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, null),
        };

        var folderSecrets = await FolderOperations.GetSecretsAsync(client, parentUid, cancellationToken).ConfigureAwait(false);

        var lookupSecrets = client.Cryptography.Node.GetAvailableNameLookupSecretsOrThrow(folderSecrets, parentUid);

        using var batchEnumerator = alternateNames.Prepend(name).Chunk(batchSize).GetEnumerator();

        string? availableName = null;

        while (availableName is null)
        {
            batchEnumerator.MoveNext();

            var batch = batchEnumerator.Current;

            var availableNameLookupPayload = client.Cryptography.Node.PrepareAvailableNameLookup(
                lookupSecrets,
                batch.Select(NodeNameEncoding.GetBytes).ToList());

            // Two names that have the same hash count once, in the position of the first, and the last of them is the one that the hash
            // stands for.
            var namesByDigest = new Dictionary<string, string>(batch.Length);

            for (var index = 0; index < batch.Length; ++index)
            {
                namesByDigest[Convert.ToHexStringLower(availableNameLookupPayload.NameHashDigests[index].Span)] = batch[index];
            }

            var nameAvailabilityRequest = new NodeNameAvailabilityRequest
            {
                ClientUid = [client.Uid],
                NameHashDigests = namesByDigest.Keys,
            };

            var response = await client.Api.Links.GetAvailableNames(parentUid.VolumeId, parentUid.LinkId, nameAvailabilityRequest, cancellationToken)
                .ConfigureAwait(false);

            if (response.AvailableNameHashDigests.Count == 0)
            {
                continue;
            }

            if (!namesByDigest.TryGetValue(response.AvailableNameHashDigests[0], out availableName))
            {
                throw new KeyNotFoundException("Unknown name hash digest received");
            }
        }

        return availableName;
    }

    public static async ValueTask<Address> GetMembershipAddressAsync(ProtonDriveClient client, NodeUid nodeUid, CancellationToken cancellationToken)
    {
        // FIXME: try to get the information from cache first
        var response = await client.Api.Links.GetContextShareAsync(nodeUid.VolumeId, nodeUid.LinkId, cancellationToken).ConfigureAwait(false);

        var (share, _) = await ShareOperations.GetShareAsync(client, response.ContextShareId, cancellationToken).ConfigureAwait(false);

        return await client.Account.GetAddressAsync(share.MembershipAddressId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates a caller-supplied node name before it is used to create, rename or move a node.
    /// Mirrors the JavaScript SDK's <c>validateNodeName</c>.
    /// </summary>
    /// <param name="name">The name provided by the caller.</param>
    /// <returns><see cref="ValidationException"/> when the name is empty or longer than <see cref="MaxNodeNameLength"/> characters, <c>null</c> otherwise.</returns>
    public static Exception? ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return new ValidationException("Name must not be empty");
        }

        if (name.Length > MaxNodeNameLength)
        {
            return new ValidationException($"Name must be {MaxNodeNameLength} characters long at most");
        }

        return null;
    }

    public static bool ValidateName(
        Result<string, DecryptionError> decryptionResult,
        out Result<string, ProtonDriveError> nameResult)
    {
        if (!decryptionResult.TryGetValueElseError(out var name, out var decryptionError))
        {
            nameResult = decryptionError;
            return false;
        }

        // A name coming from the server must not fail the whole conversion: validate with the same
        // rules as caller-supplied names, but capture any violation as a per-node error instead of throwing.
        var nameValidationException = ValidateName(name);
        if (nameValidationException != null)
        {
            nameResult = new InvalidNameError(name, nameValidationException.Message);
            return false;
        }

        nameResult = name;
        return true;
    }

    private static async ValueTask<FolderNode?> GetFreshExistingMyFilesFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var (volumeDto, shareDto, linkDetailsDto) = await client.Api.Shares.GetMyFilesShareAsync(cancellationToken).ConfigureAwait(false);

        await client.Cache.SetMainVolumeIdAsync(volumeDto.Id, cancellationToken).ConfigureAwait(false);

        var decryptedShare = await ShareOperations.DecryptShareAsync(
            client,
            shareDto.Id,
            creationTime: null,
            shareDto.MembershipAddressId,
            shareDto.Key,
            shareDto.Passphrase,
            shareDto.PassphraseSignature,
            shareDto.CreatorEmailAddress,
            cancellationToken).ConfigureAwait(false);

        var shareSecrets = decryptedShare.Secrets;

        await client.Cache.SetShareAsync(shareDto.Id, shareSecrets, cancellationToken).ConfigureAwait(false);

        var conversionResult = await DtoToMetadataConverter.ConvertDtoToNodeMetadataAsync(
            client,
            volumeDto.Id,
            linkDetailsDto,
            shareSecrets,
            cancellationToken).ConfigureAwait(false);

        await client.Cache.SetNodeAsync(conversionResult.Metadata.Node.Uid, conversionResult.Metadata.Secrets, cancellationToken).ConfigureAwait(false);

        return conversionResult.Metadata.GetFolderNodeOrThrow();
    }

    private static async ValueTask<FolderNode> CreateMyFilesFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var (_, _, folderNode) = await VolumeOperations.CreateVolumeAsync(client, cancellationToken).ConfigureAwait(false);

        return folderNode;
    }
}
