using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Api.Photos;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes;

internal static partial class PhotoOperations
{
    private const int DraftLinkState = 0;
    private const int ActiveLinkState = 1;
    private const int TrashedLinkState = 2;

    // The photos duplicates endpoint accepts at most 150 name hashes per request.
    private const int MaxNameHashesPerDuplicatesRequest = 150;

    private const int FavoritePayloadBatchSize = 20;

    // How many photos are loaded and re-encrypted at once, before being split into same/cross-volume API batches.
    private const int PhotoTransferLoadBatchSize = 20;

    // The transfer-multiple and add-multiple endpoints cap how many links (main + related photos) a single request may carry.
    private const int MaxLinksPerTransferBatch = 10;

    // The remove-multiple endpoint takes a list of links; JS sends 10 at a time.
    private const int MaxPhotosPerRemoveBatch = 10;

    /// <summary>Sends one batch of same-volume payloads to the target-specific API endpoint and maps the outcomes.</summary>
    private delegate ValueTask<IReadOnlyList<IdentifiedResult<NodeUid, Exception>>> SameVolumeBatchHandler(
        ProtonDriveClient client,
        NodeUid targetNodeUid,
        IReadOnlyList<TransferEncryptedPhotoPayload> payloads,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids,
        CancellationToken cancellationToken);

    public static async ValueTask<AlbumNode> CreateAlbumAsync(ProtonDriveClient client, string name, CancellationToken cancellationToken)
    {
        if (NodeOperations.ValidateName(name) is { } validationException)
        {
            throw validationException;
        }

        var rootFolder = await PhotosNodeOperations.GetOrCreatePhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);
        var parentSecrets = await FolderOperations.GetSecretsToCreateChildAsync(client, rootFolder.Uid, cancellationToken).ConfigureAwait(false);

        var membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, rootFolder.Uid, cancellationToken).ConfigureAwait(false);

        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);

        var creationPayload = client.Cryptography.Photo.PrepareAlbumCreation(
            parentSecrets,
            NodeNameEncoding.GetBytes(name),
            signingKey,
            extendedAttributes: null);

        var request = new CreateAlbumRequest
        {
            Locked = false,
            Link = new AlbumLinkCreationRequest
            {
                Name = creationPayload.Node.Name,
                NameHashDigest = creationPayload.Node.NameHashDigest,
                Key = creationPayload.Node.Key,
                Passphrase = creationPayload.Node.Passphrase,
                PassphraseSignature = creationPayload.Node.PassphraseSignature,
                SignatureEmailAddress = membershipAddress.EmailAddress,
                HashKey = creationPayload.HashKey,
                ExtendedAttributes = creationPayload.ExtendedAttributes,
            },
        };

        var response = await client.Api.Photos.CreateAlbumAsync(rootFolder.Uid.VolumeId, request, cancellationToken).ConfigureAwait(false);

        var albumUid = new NodeUid(rootFolder.Uid.VolumeId, response.Album.Link.LinkId);

        var secrets = new FileOrFolderSecrets(rootFolder.Uid, creationPayload.Secrets);

        await client.Cache.SetNodeAsync(albumUid, secrets, cancellationToken).ConfigureAwait(false);

        var author = new Author { EmailAddress = membershipAddress.EmailAddress };

        var isOnOwnVolume = await VolumeOperations.IsOwnVolumeAsync(client, albumUid.VolumeId, cancellationToken).ConfigureAwait(false);

        return new AlbumNode(new FolderNode
        {
            Uid = albumUid,
            ParentUid = rootFolder.Uid,
            Name = name,
            NameAuthor = author,
            KeyAuthor = author,
            CreationTime = DateTime.UtcNow,
            OwnedBy = rootFolder.OwnedBy,
            IsShared = false,
            IsSharedByUrl = false,
            DirectRole = isOnOwnVolume ? MemberRole.Admin : MemberRole.Inherited,
            Errors = [],
        })
        {
            PhotoCount = 0,
            CoverPhotoUid = null,
            LastActivityTime = null,
        };
    }

    public static async IAsyncEnumerable<NodeUid> EnumerateSharedWithMeAlbumUidsAsync(
        ProtonDriveClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var anchorId = default(LinkId?);
        var mustTryMoreResults = true;

        while (mustTryMoreResults)
        {
            var response = await client.Api.Photos.GetSharedAlbumsAsync(anchorId, cancellationToken).ConfigureAwait(false);

            foreach (var album in response.Albums)
            {
                yield return new NodeUid(album.VolumeId, album.LinkId);
            }

            anchorId = response.AnchorId;
            mustTryMoreResults = response.More && anchorId is not null;
        }
    }

    public static async IAsyncEnumerable<PhotoDuplicateResult> FindDuplicatesAsync(
        ProtonDriveClient client,
        IReadOnlyList<PhotoDuplicateQuery> queries,
        IReadOnlySet<PhotoDuplicateMatchType> matchTypes,
        Func<string, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> computeContentSha1,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (queries.Count == 0)
        {
            yield break;
        }

        var photosRoot = await PhotosNodeOperations.GetOrCreatePhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);

        var rootSecrets = await FolderOperations.GetSecretsAsync(client, photosRoot.Uid, cancellationToken).ConfigureAwait(false);

        var hashingSecrets = client.Cryptography.Photo.GetPhotoContentHashingSecretsOrThrow(rootSecrets);

        var logger = client.Telemetry.GetLogger("Photos");

        var results = FindDuplicatesAsync(
            logger,
            client.Api.Photos,
            client.Cryptography.Photo,
            photosRoot.Uid.VolumeId,
            hashingSecrets,
            queries,
            matchTypes,
            computeContentSha1,
            cancellationToken);

        await foreach (var result in results.ConfigureAwait(false))
        {
            yield return result;
        }
    }

    public static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> UpdatePhotosAsync(
        ProtonDriveClient client,
        IReadOnlyList<PhotoTagsUpdate> updates,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var preparation in EnumerateNodeUidsWithFavoritePayloadsAsync(client, updates, cancellationToken).ConfigureAwait(false))
        {
            var update = preparation.Update;

            if (preparation.Error is { } error)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(update.NodeUid, error);
                continue;
            }

            Result<Exception> result;
            try
            {
                await ApplyTagUpdateAsync(client, update, preparation.FavoriteRequest, cancellationToken).ConfigureAwait(false);

                result = Result<Exception>.Success;
            }
            catch (Exception exception)
            {
                result = exception;
            }

            yield return new IdentifiedResult<NodeUid, Exception>(update.NodeUid, result);
        }
    }

    /// <summary>
    /// Copies each photo into the user's own timeline: same-volume photos are moved via <c>transfer-multiple</c>,
    /// cross-volume photos (e.g. from shared-with-me albums) are copied via the generic copy endpoint.
    /// Mirrors the JS <c>saveToTimeline</c>, including the single retry when the server reports missing related photos.
    /// </summary>
    public static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> SavePhotosToTimelineAsync(
        ProtonDriveClient client,
        IReadOnlyList<NodeUid> photoUids,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (photoUids.Count == 0)
        {
            yield break;
        }

        var target = await ResolveTimelineTargetAsync(client, cancellationToken).ConfigureAwait(false);

        await foreach (var result in TransferPhotosToTargetAsync(client, target, photoUids, TransferSameVolumeBatchAsync, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return result;
        }
    }

    /// <summary>
    /// Adds each photo to the given album: same-volume photos are added via <c>add-multiple</c>,
    /// cross-volume photos (e.g. from a shared-with-me album or another user's timeline) are copied via the generic copy endpoint.
    /// Mirrors the JS <c>AddToAlbumProcess</c>, including the single retry when the server reports missing related photos.
    /// </summary>
    public static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> AddPhotosToAlbumAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        IReadOnlyList<NodeUid> photoUids,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (photoUids.Count == 0)
        {
            yield break;
        }

        var target = await ResolveTargetAsync(client, albumUid, cancellationToken).ConfigureAwait(false);

        await foreach (var result in TransferPhotosToTargetAsync(client, target, photoUids, AddToAlbumSameVolumeBatchAsync, cancellationToken)
            .ConfigureAwait(false))
        {
            yield return result;
        }
    }

    /// <summary>
    /// Removes photos from an album without deleting them, yielding one result per photo. A failed request fails every
    /// photo it carried, as the API reports a single outcome per request. Mirrors the JS <c>removePhotosFromAlbum</c>.
    /// </summary>
    public static IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> RemovePhotosFromAlbumAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        IReadOnlyList<NodeUid> photoUids,
        CancellationToken cancellationToken)
    {
        return RemovePhotosFromAlbumInBatchesAsync(client, albumUid, photoUids, MaxPhotosPerRemoveBatch, cancellationToken);
    }

    /// <summary>
    /// Renames an album and/or sets its cover photo, returning the album as the server now reports it.
    /// With neither a name nor a cover, nothing is sent and the album is returned as it is.
    /// </summary>
    public static async ValueTask<AlbumNode> UpdateAlbumAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        string? name,
        NodeUid? coverPhotoUid,
        CancellationToken cancellationToken)
    {
        if (name is not null && NodeOperations.ValidateName(name) is { } validationException)
        {
            throw validationException;
        }

        if (coverPhotoUid is { } cover && cover.VolumeId != albumUid.VolumeId)
        {
            throw new ValidationException("The cover photo must be in the same volume as the album");
        }

        var metadata = await NodeOperations.GetNodeMetadataAsync(client, albumUid, cancellationToken).ConfigureAwait(false);

        if (metadata.Node is not AlbumNode album)
        {
            throw new InvalidOperationException($"Node {albumUid} is not an album.");
        }

        if (name is null && coverPhotoUid is null)
        {
            return album;
        }

        AlbumLinkUpdate? linkUpdate = null;

        if (name is not null)
        {
            var parentUid = album.ParentUid ?? throw new InvalidOperationException($"Parent not available for {albumUid}");

            var renameSecrets = client.Cryptography.Node.GetRenameSecretsOrThrow(metadata.Secrets.NodeSecrets, albumUid);

            var parentSecrets = await FolderOperations.GetSecretsToCreateChildAsync(client, parentUid, cancellationToken).ConfigureAwait(false);

            var membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, parentUid, cancellationToken).ConfigureAwait(false);

            var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);

            var renamePayload = client.Cryptography.Photo.PrepareAlbumRename(parentSecrets, renameSecrets, NodeNameEncoding.GetBytes(name), signingKey);

            linkUpdate = new AlbumLinkUpdate
            {
                Name = renamePayload.Name,
                NameHashDigest = renamePayload.NameHashDigest,
                OriginalNameHashDigest = metadata.NameHashDigest,
                NameSignatureEmailAddress = membershipAddress.EmailAddress,
            };
        }

        var request = new UpdateAlbumRequest { CoverLinkId = coverPhotoUid?.LinkId, Link = linkUpdate };

        await client.Api.Photos.UpdateAlbumAsync(albumUid.VolumeId, albumUid.LinkId, request, cancellationToken).ConfigureAwait(false);

        var updatedNode = await NodeOperations.TryGetNodeAsync(client, albumUid, cancellationToken).ConfigureAwait(false);

        return updatedNode as AlbumNode ?? throw new NodeNotFoundException(albumUid);
    }

    /// <summary>
    /// Permanently deletes an album. Photos already in the timeline are unaffected; if the album also has photos
    /// that exist only in it, the delete fails unless <paramref name="force"/> (permanently delete them too) or
    /// <paramref name="saveToTimeline"/> (move them to the timeline first, then delete) is set.
    /// </summary>
    public static ValueTask DeleteAlbumAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        bool force,
        bool saveToTimeline,
        CancellationToken cancellationToken)
    {
        return DeleteAlbumCoreAsync(client, albumUid, force, saveToTimeline, SavePhotosToTimelineAsync, cancellationToken);
    }

    internal static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> RemovePhotosFromAlbumInBatchesAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        IReadOnlyList<NodeUid> photoUids,
        int batchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var sameVolumePhotoUids = new List<NodeUid>(photoUids.Count);

        foreach (var photoUid in photoUids)
        {
            if (photoUid.VolumeId != albumUid.VolumeId)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(photoUid, new ValidationException("The photo must be in the same volume as the album"));
                continue;
            }

            sameVolumePhotoUids.Add(photoUid);
        }

        foreach (var batch in sameVolumePhotoUids.Chunk(batchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = new MultipleLinksNullaryRequest { LinkIds = batch.Select(photoUid => photoUid.LinkId).ToList() };

            Exception? error = null;

            try
            {
                await client.Api.Photos.RemovePhotosFromAlbumAsync(albumUid.VolumeId, albumUid.LinkId, request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                error = exception;
            }

            foreach (var photoUid in batch)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(photoUid, error is null ? Result<Exception>.Success : error);
            }
        }
    }

    internal static async ValueTask DeleteAlbumCoreAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        bool force,
        bool saveToTimeline,
        Func<ProtonDriveClient, IReadOnlyList<NodeUid>, CancellationToken, IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>>> savePhotosToTimeline,
        CancellationToken cancellationToken)
    {
        try
        {
            await DeleteAlbumAndMapErrorsAsync(client, albumUid, force, cancellationToken).ConfigureAwait(false);
        }
        catch (AlbumContainsPhotosNotInTimelineException exception) when (saveToTimeline && exception.PhotosOnlyInAlbumNodeUids.Count > 0)
        {
            await foreach (var result in savePhotosToTimeline(client, exception.PhotosOnlyInAlbumNodeUids, cancellationToken).ConfigureAwait(false))
            {
                if (result.TryGetError(out var error))
                {
                    // The error was thrown and caught deeper down; rethrowing it directly would overwrite its original stack trace.
                    ExceptionDispatchInfo.Capture(error).Throw();
                }
            }

            // The retry goes through the same mapping, so a photo added meanwhile is still reported as the domain exception.
            await DeleteAlbumAndMapErrorsAsync(client, albumUid, force, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Groups payloads so no <c>transfer-multiple</c> request exceeds <paramref name="maxLinksPerBatch"/> links,
    /// counting each payload's main photo plus its related photos. Mirrors the JS <c>createBatches</c>.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<TransferEncryptedPhotoPayload>> CreateBatches(
        IReadOnlyList<TransferEncryptedPhotoPayload> payloads,
        int maxLinksPerBatch)
    {
        var currentBatch = new List<TransferEncryptedPhotoPayload>();
        var currentLinkCount = 0;

        foreach (var payload in payloads)
        {
            var linkCount = 1 + payload.RelatedPhotos.Count;

            // Never emit an empty batch, so a single over-sized payload still goes out on its own.
            if (currentBatch.Count > 0 && currentLinkCount + linkCount > maxLinksPerBatch)
            {
                yield return currentBatch;
                currentBatch = [];
                currentLinkCount = 0;
            }

            currentBatch.Add(payload);
            currentLinkCount += linkCount;
        }

        if (currentBatch.Count > 0)
        {
            yield return currentBatch;
        }
    }

    /// <summary>Maps <c>transfer-multiple</c> per-link outcomes to results, mirroring the JS handling in <c>transferPhotos</c>.</summary>
    internal static IReadOnlyList<IdentifiedResult<NodeUid, Exception>> RecordTransferOutcomes(
        VolumeId volumeId,
        IReadOnlyList<TransferEncryptedPhotoPayload> payloads,
        IReadOnlyList<TransferPhotoResponsePair> responses,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids)
    {
        var errorsByUid = new Dictionary<NodeUid, Exception>();

        foreach (var pair in responses)
        {
            if (pair.Response.IsSuccess)
            {
                continue;
            }

            var nodeUid = new NodeUid(volumeId, pair.LinkId);

            errorsByUid[nodeUid] = pair.Response.Details?.Missing is { Count: > 0 } missing
                ? new MissingRelatedPhotosException(missing.Select(linkId => new NodeUid(volumeId, linkId)).ToList())
                : new ProtonApiException(pair.Response);
        }

        var outcomes = new List<IdentifiedResult<NodeUid, Exception>>(payloads.Count);

        // Report only the main photos, mirroring JS transferPhotos: the response keys errors by link ID and
        // only main payloads are enumerated, so a related photo's own failure is not reported (the
        // missing-related case is keyed on the main link) and a main photo without a response entry counts as success.
        foreach (var nodeUid in payloads.Select(payload => payload.NodeUid))
        {
            if (RecordOutcome(nodeUid, errorsByUid.GetValueOrDefault(nodeUid), queue, retriedPhotoUids) is { } outcome)
            {
                outcomes.Add(outcome);
            }
        }

        return outcomes;
    }

    /// <summary>
    /// Streams one result per query as soon as it is known. Names are hashed and deduplicated, then looked up
    /// in requests of at most <see cref="MaxNameHashesPerDuplicatesRequest"/> name hashes.
    /// Within each request, queries that need no content SHA-1 come first, then the ones that do.
    /// </summary>
    /// <remarks>
    /// The remote photos are first reduced to the ones whose type is in <paramref name="matchTypes"/>.
    /// An unfinished upload is a duplicate on its name alone. An active, trashed or deleted photo is a duplicate only
    /// when its content hash matches too, so the SHA-1 is requested only when one of them remains to compare with.
    /// </remarks>
    internal static async IAsyncEnumerable<PhotoDuplicateResult> FindDuplicatesAsync(
        ILogger logger,
        IPhotosApiClient photosApi,
        IPhotoCryptography photoCryptography,
        VolumeId volumeId,
        PhotoContentHashingSecrets hashingSecrets,
        IReadOnlyList<PhotoDuplicateQuery> queries,
        IReadOnlySet<PhotoDuplicateMatchType> matchTypes,
        Func<string, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> computeContentSha1,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var queriesByNameHash = queries
            .Select(query => (
                Query: query,
                NameHash: photoCryptography.PrepareDuplicateSearch(hashingSecrets, NodeNameEncoding.GetBytes(query.Name)).NameHashDigest))
            .GroupBy(item => Convert.ToHexStringLower(item.NameHash.Span))
            .ToList();

        var batches = queriesByNameHash.Chunk(MaxNameHashesPerDuplicatesRequest).ToList();
        var matchCounts = new MatchCounts();

        LogLookupStarted(logger, queries.Count, queriesByNameHash.Count, batches.Count);

        foreach (var batch in batches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var nameHashes = batch.Select(group => group.First().NameHash).ToList();

            var response = await photosApi.FindDuplicatesAsync(volumeId, nameHashes, cancellationToken).ConfigureAwait(false);

            var remotePhotosByNameHash = response.DuplicateHashes
                .Where(remotePhoto => !remotePhoto.Hash.IsEmpty)
                .ToLookup(remotePhoto => Convert.ToHexStringLower(remotePhoto.Hash.Span));

            var needingContent =
                new List<(PhotoDuplicateQuery Query, IReadOnlyList<PhotoDuplicateMatch> Drafts, IReadOnlyList<RemotePhoto> Candidates)>();

            foreach (var group in batch)
            {
                var (drafts, candidates) = SelectRemotePhotos(logger, remotePhotosByNameHash[group.Key], volumeId, matchTypes);

                foreach (var (query, _) in group)
                {
                    if (candidates.Count > 0)
                    {
                        needingContent.Add((query, drafts, candidates));
                        continue;
                    }

                    matchCounts.Add(drafts);

                    yield return ToDuplicateResult(query, drafts);
                }
            }

            LogBatchResolved(logger, nameHashes.Count, response.DuplicateHashes.Count, needingContent.Count);

            foreach (var (query, drafts, candidates) in needingContent)
            {
                var (result, matches) = await MatchContentAsync(
                        logger,
                        query,
                        drafts,
                        candidates,
                        photoCryptography,
                        hashingSecrets,
                        computeContentSha1,
                        cancellationToken)
                    .ConfigureAwait(false);

                matchCounts.Add(matches);

                yield return result;
            }
        }

        LogLookupCompleted(logger, queries.Count, matchCounts.Timeline, matchCounts.Removed, matchCounts.Draft);
    }

    /// <summary>Builds the <c>add-multiple</c> request from the given payloads (main + related, flattened) and maps the outcomes.</summary>
    internal static async ValueTask<IReadOnlyList<IdentifiedResult<NodeUid, Exception>>> AddToAlbumSameVolumeBatchAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        IReadOnlyList<TransferEncryptedPhotoPayload> payloads,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids,
        CancellationToken cancellationToken)
    {
        var volumeId = albumUid.VolumeId;

        var albumData = payloads
            .SelectMany(payload => payload.RelatedPhotos.Prepend(payload))
            .Select(ToAlbumPhotoLinkItem)
            .ToList();

        var request = new AddPhotosToAlbumRequest { AlbumData = albumData };

        var response = await client.Api.Photos.AddPhotosToAlbumAsync(volumeId, albumUid.LinkId, request, cancellationToken).ConfigureAwait(false);

        return RecordTransferOutcomes(volumeId, payloads, response.Responses, queue, retriedPhotoUids);
    }

    internal static async ValueTask<IReadOnlyList<IdentifiedResult<NodeUid, Exception>>> TransferSameVolumeBatchAsync(
        ProtonDriveClient client,
        NodeUid targetNodeUid,
        IReadOnlyList<TransferEncryptedPhotoPayload> payloads,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids,
        CancellationToken cancellationToken)
    {
        var volumeId = targetNodeUid.VolumeId;

        // Every payload is signed by the timeline membership address, so the name signature email is uniform.
        var nameSignatureEmail = payloads[0].NameSignatureEmailAddress;
        if (payloads.Any(payload => payload.NameSignatureEmailAddress != nameSignatureEmail))
        {
            throw new InvalidOperationException("All photos must share the same name signature email");
        }

        var links = payloads
            .SelectMany(payload => payload.RelatedPhotos.Prepend(payload))
            .Select(ToTransferPhotoLinkItem)
            .ToList();

        var request = new TransferPhotosRequest
        {
            ParentLinkId = targetNodeUid.LinkId,
            Links = links,
            NameSignatureEmailAddress = nameSignatureEmail,

            // Required by the API only when moving an anonymous node.
            SignatureEmailAddress = null,
        };

        var response = await client.Api.Photos.TransferPhotosAsync(volumeId, request, cancellationToken).ConfigureAwait(false);

        return RecordTransferOutcomes(volumeId, payloads, response.Responses, queue, retriedPhotoUids);
    }

    /// <summary>
    /// Keeps the remote photos whose type is in <paramref name="matchTypes"/>, split into the drafts, which match on name alone,
    /// and the candidates, which also need a matching content hash. A photo that cannot be mapped to a match is skipped.
    /// </summary>
    private static (IReadOnlyList<PhotoDuplicateMatch> Drafts, IReadOnlyList<RemotePhoto> Candidates) SelectRemotePhotos(
        ILogger logger,
        IEnumerable<FoundDuplicateDto> remotePhotos,
        VolumeId volumeId,
        IReadOnlySet<PhotoDuplicateMatchType> matchTypes)
    {
        var drafts = new List<PhotoDuplicateMatch>();
        var candidates = new List<RemotePhoto>();

        foreach (var remotePhoto in remotePhotos)
        {
            var match = ToMatch(remotePhoto, volumeId);
            if (match is null)
            {
                LogRemotePhotoSkipped(logger, remotePhoto.LinkState);
                continue;
            }

            if (!matchTypes.Contains(GetMatchType(match)))
            {
                continue;
            }

            if (match is PhotoDuplicateMatch.Timeline { IsUnfinishedUpload: true })
            {
                drafts.Add(match);
                continue;
            }

            // Without a content hash, a photo can never match on content.
            if (!remotePhoto.ContentHash.IsEmpty)
            {
                candidates.Add(new RemotePhoto(match, remotePhoto.ContentHash));
            }
        }

        return (drafts, candidates);
    }

    private static async ValueTask<(PhotoDuplicateResult Result, IReadOnlyList<PhotoDuplicateMatch> Matches)> MatchContentAsync(
        ILogger logger,
        PhotoDuplicateQuery query,
        IReadOnlyList<PhotoDuplicateMatch> drafts,
        IReadOnlyList<RemotePhoto> candidates,
        IPhotoCryptography photoCryptography,
        PhotoContentHashingSecrets hashingSecrets,
        Func<string, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> computeContentSha1,
        CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> contentSha1Digest;
        try
        {
            // Only compute the (potentially expensive) content hash once we know a name already matches.
            contentSha1Digest = await computeContentSha1(query.QueryId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogContentSha1Failed(logger, query.QueryId, exception);

            return (new PhotoDuplicateResult(query.QueryId, PhotoDuplicateStatus.Error, [], exception), []);
        }

        var contentHash = photoCryptography.HashPhotoContent(hashingSecrets, contentSha1Digest);

        var matches = drafts
            .Concat(candidates.Where(candidate => candidate.ContentHash.Span.SequenceEqual(contentHash.Span)).Select(candidate => candidate.Match))
            .ToList();

        return (ToDuplicateResult(query, matches), matches);
    }

    private static PhotoDuplicateResult ToDuplicateResult(PhotoDuplicateQuery query, IReadOnlyList<PhotoDuplicateMatch> matches)
    {
        var status = matches.Count > 0 ? PhotoDuplicateStatus.Duplicate : PhotoDuplicateStatus.NotDuplicate;

        return new PhotoDuplicateResult(query.QueryId, status, matches, Error: null);
    }

    /// <summary>
    /// Maps a remote photo to its match: a draft (link state 0), an active photo (1), a trashed photo (2) or a deleted photo (no link state).
    /// Returns null when the photo has an unknown link state, or when a draft or active photo has no link ID to identify it.
    /// </summary>
    private static PhotoDuplicateMatch? ToMatch(FoundDuplicateDto remotePhoto, VolumeId volumeId)
    {
        NodeUid? nodeUid = remotePhoto.LinkId is { } linkId ? new NodeUid(volumeId, linkId) : null;

        return remotePhoto.LinkState switch
        {
            DraftLinkState when nodeUid is { } draftUid => new PhotoDuplicateMatch.Timeline(draftUid, IsUnfinishedUpload: true, remotePhoto.ClientUid),
            ActiveLinkState when nodeUid is { } activeUid => new PhotoDuplicateMatch.Timeline(activeUid, IsUnfinishedUpload: false, ClientUid: null),
            TrashedLinkState or null => new PhotoDuplicateMatch.Removed(nodeUid),
            _ => null,
        };
    }

    private static PhotoDuplicateMatchType GetMatchType(PhotoDuplicateMatch match)
    {
        return match switch
        {
            PhotoDuplicateMatch.Timeline => PhotoDuplicateMatchType.Timeline,
            PhotoDuplicateMatch.Removed => PhotoDuplicateMatchType.Removed,
            _ => throw new ArgumentOutOfRangeException(nameof(match), match, "Unknown photo duplicate match"),
        };
    }

    /// <summary>
    /// Drives a photo transfer to <paramref name="target"/>: same-volume photos go through
    /// <paramref name="sameVolumeBatchAsync"/>, cross-volume photos are copied via the generic copy endpoint.
    /// Shared by <see cref="SavePhotosToTimelineAsync"/> and <see cref="AddPhotosToAlbumAsync"/>, which differ only in
    /// the resolved target and which same-volume API call is made. Retries once per photo when the server reports
    /// missing related photos.
    /// </summary>
    private static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> TransferPhotosToTargetAsync(
        ProtonDriveClient client,
        PhotoTransferTarget target,
        IReadOnlyList<NodeUid> photoUids,
        SameVolumeBatchHandler sameVolumeBatchAsync,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A photo that comes back needing related photos is re-queued once with the reported UIDs.
        var queue = new Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem>(
            photoUids.Select(uid => new PhotoTransferPayloadBuilder.PhotoPayloadItem(uid, [])));
        var retriedPhotoUids = new HashSet<NodeUid>();

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batch = DequeueBatch(queue, PhotoTransferLoadBatchSize);

            var (payloads, errors) = await PhotoTransferPayloadBuilder.BuildPayloadsAsync(
                client,
                batch,
                target.NodeUid,
                target.Secrets,
                target.AddressId,
                target.EmailAddress,
                cancellationToken).ConfigureAwait(false);

            // Build errors (including "already in the target") are reported per node, not silently skipped.
            foreach (var (nodeUid, error) in errors)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(nodeUid, error);
            }

            var sameVolumePayloads = payloads.Where(payload => payload.NodeUid.VolumeId == target.NodeUid.VolumeId).ToList();
            var crossVolumePayloads = payloads.Where(payload => payload.NodeUid.VolumeId != target.NodeUid.VolumeId).ToList();

            // Results stream out as each batch resolves, so successes from earlier batches survive a later transport failure.
            foreach (var transferBatch in CreateBatches(sameVolumePayloads, MaxLinksPerTransferBatch))
            {
                var outcomes = await sameVolumeBatchAsync(client, target.NodeUid, transferBatch, queue, retriedPhotoUids, cancellationToken)
                    .ConfigureAwait(false);

                foreach (var outcome in outcomes)
                {
                    yield return outcome;
                }
            }

            foreach (var payload in crossVolumePayloads)
            {
                var outcome = await CopyCrossVolumePhotoAsync(client, target.NodeUid, payload, queue, retriedPhotoUids, cancellationToken)
                    .ConfigureAwait(false);

                // A photo re-queued for missing related photos has no terminal outcome yet.
                if (outcome is { } resolved)
                {
                    yield return resolved;
                }
            }
        }
    }

    /// <summary>
    /// Yields one preparation per update, non-favorites pass through;
    /// favorites carry a payload re-encrypted for the timeline root (or none when already there),
    /// with per-photo failures reported rather than thrown.
    /// Mirrors the JS <c>iterateNodeUidsWithFavoritePayloads</c>.
    /// </summary>
    private static async IAsyncEnumerable<FavoritePreparation> EnumerateNodeUidsWithFavoritePayloadsAsync(
        ProtonDriveClient client,
        IReadOnlyList<PhotoTagsUpdate> updates,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Non-favorite updates don't need the timeline root, so pass them through first.
        foreach (var update in updates.Where(update => !update.TagsToAdd.Contains(PhotoTag.Favorite)))
        {
            yield return new FavoritePreparation(update, FavoriteRequest: null, Error: null);
        }

        var favoriteUpdates = updates.Where(update => update.TagsToAdd.Contains(PhotoTag.Favorite)).ToList();
        if (favoriteUpdates.Count == 0)
        {
            yield break;
        }

        // Favoriting re-encrypts each photo for the user's timeline root; resolve that target and its keys once.
        PhotoTransferTarget? resolvedTarget = null;
        Exception? resolutionError = null;
        try
        {
            resolvedTarget = await ResolveTimelineTargetAsync(client, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            resolutionError = exception;
        }

        if (resolvedTarget is not { } target)
        {
            foreach (var update in favoriteUpdates)
            {
                yield return new FavoritePreparation(update, FavoriteRequest: null, resolutionError);
            }

            yield break;
        }

        // Batch favorites so payloads stream through rather than all being built up front.
        foreach (var batch in favoriteUpdates.Chunk(FavoritePayloadBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (payloads, errors) = await PhotoTransferPayloadBuilder.BuildPayloadsAsync(
                client,
                batch.Select(update => new PhotoTransferPayloadBuilder.PhotoPayloadItem(update.NodeUid, [])).ToList(),
                target.NodeUid,
                target.Secrets,
                target.AddressId,
                target.EmailAddress,
                cancellationToken).ConfigureAwait(false);

            var requestsByUid = payloads.ToDictionary(
                payload => payload.NodeUid,
                payload => new FavoritePhotoRequest { PhotoData = ToFavoritePhotoData(payload) });

            foreach (var update in batch)
            {
                // A build error other than "already in the timeline root" fails just that favorite.
                if (errors.TryGetValue(update.NodeUid, out var buildError) && buildError is not PhotoAlreadyInTargetException)
                {
                    yield return new FavoritePreparation(update, FavoriteRequest: null, buildError);
                    continue;
                }

                // Already in the timeline root → no payload, bodyless favorite.
                requestsByUid.TryGetValue(update.NodeUid, out var favoriteRequest);

                yield return new FavoritePreparation(update, favoriteRequest, Error: null);
            }
        }
    }

    private static async ValueTask ApplyTagUpdateAsync(
        ProtonDriveClient client,
        PhotoTagsUpdate update,
        FavoritePhotoRequest? favoriteRequest,
        CancellationToken cancellationToken)
    {
        var volumeId = update.NodeUid.VolumeId;
        var linkId = update.NodeUid.LinkId;

        if (update.TagsToAdd.Contains(PhotoTag.Favorite))
        {
            // No payload (already in the timeline root) → bodyless favorite.
            if (favoriteRequest is { } request)
            {
                await client.Api.Photos.SetPhotoFavoriteAsync(volumeId, linkId, request, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await client.Api.Photos.SetPhotoFavoriteAsync(volumeId, linkId, cancellationToken).ConfigureAwait(false);
            }
        }

        var tagsToAdd = update.TagsToAdd.Where(tag => tag != PhotoTag.Favorite).Select(tag => (int)tag).ToList();
        if (tagsToAdd.Count > 0)
        {
            await client.Api.Photos.AddPhotoTagsAsync(volumeId, linkId, tagsToAdd, cancellationToken).ConfigureAwait(false);
        }

        if (update.TagsToRemove.Count > 0)
        {
            var tagsToRemove = update.TagsToRemove.Select(tag => (int)tag).ToList();
            await client.Api.Photos.RemovePhotoTagsAsync(volumeId, linkId, tagsToRemove, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async ValueTask<PhotoTransferTarget> ResolveTimelineTargetAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var timelineRoot = await PhotosNodeOperations.GetOrCreatePhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);

        return await ResolveTargetAsync(client, timelineRoot.Uid, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<PhotoTransferTarget> ResolveTargetAsync(ProtonDriveClient client, NodeUid targetNodeUid, CancellationToken cancellationToken)
    {
        var targetSecrets = await FolderOperations.GetSecretsToCreateChildAsync(client, targetNodeUid, cancellationToken).ConfigureAwait(false);

        var membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, targetNodeUid, cancellationToken).ConfigureAwait(false);

        return new PhotoTransferTarget(targetNodeUid, targetSecrets, membershipAddress.Id, membershipAddress.EmailAddress);
    }

    private static FavoritePhotoData ToFavoritePhotoData(TransferEncryptedPhotoPayload payload)
    {
        return new FavoritePhotoData
        {
            NameHashDigest = payload.NameHashDigest,
            Name = payload.Name,
            NameSignatureEmailAddress = payload.NameSignatureEmailAddress,
            Passphrase = payload.Passphrase,
            ContentHash = payload.ContentHash,
            PassphraseSignature = payload.PassphraseSignature,
            SignatureEmailAddress = payload.SignatureEmailAddress,
            RelatedPhotos = payload.RelatedPhotos.Select(ToFavoriteRelatedPhotoItem).ToList(),
        };
    }

    private static FavoriteRelatedPhotoItem ToFavoriteRelatedPhotoItem(TransferEncryptedPhotoPayload payload)
    {
        return new FavoriteRelatedPhotoItem
        {
            LinkId = payload.NodeUid.LinkId,
            NameHashDigest = payload.NameHashDigest,
            Name = payload.Name,
            NameSignatureEmailAddress = payload.NameSignatureEmailAddress,
            Passphrase = payload.Passphrase,
            ContentHash = payload.ContentHash,
            PassphraseSignature = payload.PassphraseSignature,
            SignatureEmailAddress = payload.SignatureEmailAddress,
        };
    }

    private static List<PhotoTransferPayloadBuilder.PhotoPayloadItem> DequeueBatch(
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        int size)
    {
        var batch = new List<PhotoTransferPayloadBuilder.PhotoPayloadItem>(Math.Min(size, queue.Count));

        while (batch.Count < size && queue.TryDequeue(out var item))
        {
            batch.Add(item);
        }

        return batch;
    }

    private static async ValueTask<IdentifiedResult<NodeUid, Exception>?> CopyCrossVolumePhotoAsync(
        ProtonDriveClient client,
        NodeUid targetNodeUid,
        TransferEncryptedPhotoPayload payload,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids,
        CancellationToken cancellationToken)
    {
        var sourceVolumeId = payload.NodeUid.VolumeId;

        var request = new CopyPhotoRequest
        {
            TargetVolumeId = targetNodeUid.VolumeId,
            TargetParentLinkId = targetNodeUid.LinkId,
            NameHashDigest = payload.NameHashDigest,
            Name = payload.Name,
            NameSignatureEmailAddress = payload.NameSignatureEmailAddress,
            Passphrase = payload.Passphrase,
            PassphraseSignature = payload.PassphraseSignature,
            SignatureEmailAddress = payload.SignatureEmailAddress,
            Photos = new CopyPhotoContent
            {
                ContentHash = payload.ContentHash,
                RelatedPhotos = payload.RelatedPhotos.Select(ToCopyPhotoRelatedItem).ToList(),
            },
        };

        try
        {
            await client.Api.Photos.CopyPhotoAsync(sourceVolumeId, payload.NodeUid.LinkId, request, cancellationToken).ConfigureAwait(false);

            return RecordOutcome(payload.NodeUid, error: null, queue, retriedPhotoUids);
        }
        catch (ProtonApiException<CopyPhotoFailureResponse> exception) when (exception.Response?.Details?.Missing is { Count: > 0 } missing)
        {
            var missingNodeUids = missing.Select(linkId => new NodeUid(sourceVolumeId, linkId)).ToList();

            return RecordOutcome(payload.NodeUid, new MissingRelatedPhotosException(missingNodeUids), queue, retriedPhotoUids);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new IdentifiedResult<NodeUid, Exception>(payload.NodeUid, exception);
        }
    }

    private static async ValueTask DeleteAlbumAndMapErrorsAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        bool force,
        CancellationToken cancellationToken)
    {
        try
        {
            await client.Api.Photos.DeleteAlbumAsync(albumUid.VolumeId, albumUid.LinkId, force, cancellationToken).ConfigureAwait(false);
        }
        catch (ProtonApiException<DeleteAlbumFailureResponse> exception)
            when (exception.Response is { Code: DriveApiResponseCodes.AlbumContainsPhotosNotInTimeline } response)
        {
            var photoUids = (response.Details?.ChildLinkIDs ?? []).Select(linkId => new NodeUid(albumUid.VolumeId, linkId)).ToList();

            throw new AlbumContainsPhotosNotInTimelineException(photoUids, response);
        }
    }

    private static IdentifiedResult<NodeUid, Exception>? RecordOutcome(
        NodeUid nodeUid,
        Exception? error,
        Queue<PhotoTransferPayloadBuilder.PhotoPayloadItem> queue,
        ISet<NodeUid> retriedPhotoUids)
    {
        switch (error)
        {
            case null:
                return new IdentifiedResult<NodeUid, Exception>(nodeUid, Result<Exception>.Success);

            // Retry once with the related photos the server asked for; Add returns false once already retried.
            case MissingRelatedPhotosException missing when retriedPhotoUids.Add(nodeUid):
                queue.Enqueue(new PhotoTransferPayloadBuilder.PhotoPayloadItem(nodeUid, missing.MissingNodeUids));
                return null;

            default:
                return new IdentifiedResult<NodeUid, Exception>(nodeUid, error);
        }
    }

    private static TransferPhotoLinkItem ToTransferPhotoLinkItem(TransferEncryptedPhotoPayload payload)
    {
        return new TransferPhotoLinkItem
        {
            LinkId = payload.NodeUid.LinkId,
            NameHashDigest = payload.NameHashDigest,
            OriginalNameHashDigest = payload.OriginalNameHashDigest,
            Name = payload.Name,
            Passphrase = payload.Passphrase,
            ContentHash = payload.ContentHash,

            // The API requires a passphrase signature only for anonymous nodes, which are not moved here.
            PassphraseSignature = null,
        };
    }

    private static AlbumPhotoLinkItem ToAlbumPhotoLinkItem(TransferEncryptedPhotoPayload payload)
    {
        return new AlbumPhotoLinkItem
        {
            LinkId = payload.NodeUid.LinkId,
            NameHashDigest = payload.NameHashDigest,
            Name = payload.Name,
            NameSignatureEmailAddress = payload.NameSignatureEmailAddress,
            Passphrase = payload.Passphrase,
            ContentHash = payload.ContentHash,

            // add-multiple rejects these fields entirely, even for anonymous nodes (unlike move/copy).
            PassphraseSignature = null,
            SignatureEmailAddress = null,
        };
    }

    private static CopyPhotoRelatedItem ToCopyPhotoRelatedItem(TransferEncryptedPhotoPayload payload)
    {
        return new CopyPhotoRelatedItem
        {
            LinkId = payload.NodeUid.LinkId,
            NameHashDigest = payload.NameHashDigest,
            Name = payload.Name,
            Passphrase = payload.Passphrase,
            ContentHash = payload.ContentHash,
        };
    }

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Looking up duplicates of {QueryCount} photos: {NameHashCount} unique names in {BatchCount} requests")]
    private static partial void LogLookupStarted(ILogger logger, int queryCount, int nameHashCount, int batchCount);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Duplicates request for {NameHashCount} names returned {RemotePhotoCount} photos, {Sha1RequestCount} photos need their SHA-1")]
    private static partial void LogBatchResolved(ILogger logger, int nameHashCount, int remotePhotoCount, int sha1RequestCount);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "Duplicates lookup of {QueryCount} photos completed with matches: "
            + "{TimelineCount} timeline, {RemovedCount} removed, {DraftCount} draft")]
    private static partial void LogLookupCompleted(ILogger logger, int queryCount, int timelineCount, int removedCount, int draftCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to get the content SHA-1 of photo query {QueryId}")]
    private static partial void LogContentSha1Failed(ILogger logger, string queryId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped a remote photo with link state {LinkState}: unknown state, or no link ID")]
    private static partial void LogRemotePhotoSkipped(ILogger logger, int? linkState);

    /// <summary>An update ready to apply: null <see cref="FavoriteRequest"/> = non-favorite or bodyless favorite; non-null <see cref="Error"/> = favorite preparation failed.</summary>
    private readonly record struct FavoritePreparation(PhotoTagsUpdate Update, FavoritePhotoRequest? FavoriteRequest, Exception? Error);

    /// <summary>The target node (timeline root or album) photos are re-encrypted for, with its secrets and the address that signs.</summary>
    private readonly record struct PhotoTransferTarget(NodeUid NodeUid, NodeCreationSecrets Secrets, AddressId AddressId, string EmailAddress);

    /// <summary>A remote photo to compare by content, with the content hash the API holds for it.</summary>
    private readonly record struct RemotePhoto(PhotoDuplicateMatch Match, ReadOnlyMemory<byte> ContentHash);

    private sealed class MatchCounts
    {
        public int Timeline { get; private set; }
        public int Removed { get; private set; }
        public int Draft { get; private set; }

        public void Add(IReadOnlyList<PhotoDuplicateMatch> matches)
        {
            foreach (var match in matches)
            {
                switch (match)
                {
                    case PhotoDuplicateMatch.Timeline { IsUnfinishedUpload: true }:
                        Draft++;
                        break;
                    case PhotoDuplicateMatch.Timeline:
                        Timeline++;
                        break;
                    case PhotoDuplicateMatch.Removed:
                        Removed++;
                        break;
                }
            }
        }
    }
}
