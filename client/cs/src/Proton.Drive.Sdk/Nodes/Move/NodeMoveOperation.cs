using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes.Move;

internal static class NodeMoveOperation
{
    private const int MaximumBatchSize = 150;

    public static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> MoveMultipleAsync(
        ProtonDriveClient client,
        IEnumerable<NodeMoveItem> items,
        NodeUid targetParentUid,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, targetParentUid, cancellationToken).ConfigureAwait(false);

        var volumeId = targetParentUid.VolumeId;

        var targetParentSecrets = await FolderOperations.GetSecretsToCreateChildAsync(client, targetParentUid, cancellationToken).ConfigureAwait(false);

        var batch = new MoveBatch(MaximumBatchSize);

        var itemsWithSecrets = client.NodeProvider.EnumerateNodeSecretsAsync(
            volumeId,
            items.Select(item => (item, item.NodeUid.LinkId)),
            cancellationToken).ConfigureAwait(false);

        await foreach (var (item, secretsResult) in itemsWithSecrets)
        {
            if (NodeOperations.ValidateName(item.TargetName) is { } validationException)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(item.NodeUid, validationException);
                continue;
            }

            if (item.NodeUid.VolumeId != volumeId)
            {
                yield return new IdentifiedResult<NodeUid, Exception>(
                    item.NodeUid,
                    new InvalidOperationException($"Node {item.NodeUid} cannot have {targetParentUid} as parent"));

                continue;
            }

            if (!secretsResult.TryGetValueElseError(out var secrets, out var loadError))
            {
                yield return new IdentifiedResult<NodeUid, Exception>(item.NodeUid, loadError);
                continue;
            }

            var moveResults = PrepareItemAndAddToBatchAsync(
                client,
                item,
                secrets,
                volumeId,
                targetParentUid,
                membershipAddress,
                targetParentSecrets,
                batch,
                cancellationToken);

            await foreach (var moveResult in moveResults.ConfigureAwait(false))
            {
                yield return moveResult;
            }
        }

        while (batch.Items.Count > 0)
        {
            var moveResults = SubmitBatchAsync(
                client,
                volumeId,
                targetParentUid,
                membershipAddress.EmailAddress,
                batch,
                cancellationToken);

            await foreach (var moveResult in moveResults.ConfigureAwait(false))
            {
                yield return moveResult;
            }
        }
    }

    internal static Exception MapItemErrorToException(VolumeId volumeId, NodeUid targetParentUid, NodeUid movedNodeUid, DetailedApiResponse response)
    {
        return response.Code switch
        {
            DriveApiResponseCodes.AlreadyExists =>
                new NodeWithSameNameExistsException(volumeId, response),

            DriveApiResponseCodes.DoesNotExist =>
                new ParentFolderNotFoundException(targetParentUid, response),

            DriveApiResponseCodes.TooManyChildren =>
                new FolderCapacityExceededException(targetParentUid, response),

            DriveApiResponseCodes.NestingTooDeep =>
                new FolderNestingTooDeepException(targetParentUid, response),

            DriveApiResponseCodes.IncompatibleState =>
                new CannotMoveFavoritePhotoFromShareException(movedNodeUid, response),

            DriveApiResponseCodes.InvalidRequirements =>
                new NodeOutOfSyncException(movedNodeUid, response),

            _ => new ProtonApiException(response),
        };
    }

    private static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> PrepareItemAndAddToBatchAsync(
        ProtonDriveClient client,
        NodeMoveItem item,
        FileOrFolderSecrets secrets,
        VolumeId volumeId,
        NodeUid targetParentUid,
        Address membershipAddress,
        NodeCreationSecrets targetParentSecrets,
        MoveBatch batch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var preparation = await TryPrepareItemAsync(
            client,
            item,
            secrets,
            membershipAddress.Id,
            targetParentSecrets,
            cancellationToken).ConfigureAwait(false);

        if (preparation.TryGetValueElseError(out var movePayload, out var preparationError))
        {
            var batchItem = new NodeMoveBatchItem(
                item,
                ToApiRequest(item, secrets, movePayload),
                movePayload.NodeIsSignedAnonymously,
                CurrentNameDigestIsLocallyComputed: true);

            var results = AddToBatchAsync(
                batchItem,
                client,
                volumeId,
                targetParentUid,
                membershipAddress.EmailAddress,
                batch,
                cancellationToken);

            await foreach (var result in results.ConfigureAwait(false))
            {
                yield return result;
            }
        }
        else
        {
            yield return new IdentifiedResult<NodeUid, Exception>(item.NodeUid, preparationError);
        }
    }

    private static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> AddToBatchAsync(
        NodeMoveBatchItem batchItem,
        ProtonDriveClient client,
        VolumeId volumeId,
        NodeUid targetParentUid,
        string membershipEmailAddress,
        MoveBatch batch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!batch.TryAddToCurrentBatch(batchItem))
        {
            var results = SubmitBatchAsync(client, volumeId, targetParentUid, membershipEmailAddress, batch, cancellationToken);

            await foreach (var result in results.ConfigureAwait(false))
            {
                yield return result;
            }
        }
    }

    private static async IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> SubmitBatchAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        NodeUid targetParentUid,
        string membershipEmailAddress,
        MoveBatch batch,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (batch.Items.Count == 0)
        {
            yield break;
        }

        var batchRequest = new MoveMultipleLinksRequest
        {
            NewParentLinkId = targetParentUid.LinkId,
            Batch = batch.Items.Select(item => item.Value.ApiRequest),
            NameSignatureEmailAddress = membershipEmailAddress,
            SignatureEmailAddress = batch.IsForAnonymouslySignedNodes is true ? membershipEmailAddress : null,
        };

        var aggregateResponse = await client.Api.Links.MoveMultipleAsync(volumeId, batchRequest, cancellationToken).ConfigureAwait(false);

        foreach (var (linkId, response) in aggregateResponse.Responses)
        {
            var nodeUid = new NodeUid(volumeId, linkId);

            if (!batch.Remove(linkId, out var item))
            {
                continue;
            }

            if (!response.IsSuccess)
            {
                if (!CanBeRetried(item.Value, response))
                {
                    yield return new IdentifiedResult<NodeUid, Exception>(nodeUid, MapItemErrorToException(volumeId, targetParentUid, nodeUid, response));
                    continue;
                }

                var itemForRetryResult =
                    await PrepareItemWithRemoteNameDigestAsync(client, item.Value, response, cancellationToken).ConfigureAwait(false);

                if (!itemForRetryResult.TryGetValueElseError(out var itemForRetry, out var exception))
                {
                    yield return new IdentifiedResult<NodeUid, Exception>(nodeUid, exception);
                    continue;
                }

                batch.QueueForNextBatch(itemForRetry);
                continue;
            }

            yield return new IdentifiedResult<NodeUid, Exception>(nodeUid, Result<Exception>.Success);
        }

        foreach (var linkId in batch.Items.Keys)
        {
            var nodeUid = new NodeUid(volumeId, linkId);

            yield return new IdentifiedResult<NodeUid, Exception>(nodeUid, new NodeNotFoundException(nodeUid));
        }

        batch.StartNextBatch();
        yield break;

        static bool CanBeRetried(NodeMoveBatchItem item, ApiResponse response)
            => response.Code is DriveApiResponseCodes.InvalidRequirements && item.CurrentNameDigestIsLocallyComputed;
    }

    private static async ValueTask<Result<NodeMovePayload, Exception>> TryPrepareItemAsync(
        ProtonDriveClient client,
        NodeMoveItem item,
        FileOrFolderSecrets secrets,
        AddressId addressId,
        NodeCreationSecrets targetParentSecrets,
        CancellationToken cancellationToken)
    {
        MoveSecrets moveSecrets;
        NodeCreationSecrets currentParentSecrets;

        try
        {
            moveSecrets = client.Cryptography.Node.GetMoveSecretsOrThrow(secrets.NodeSecrets, item.NodeUid);

            currentParentSecrets = await FolderOperations
                .GetSecretsToCreateChildAsync(client, item.CurrentParentUid, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return exception;
        }

        AddressSigningKey signingKey;

        try
        {
            // Never disposed: the account client owns the key and may return the same key object to the next item.
            signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(addressId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the cancellation of the operation stops it: whatever the fetch raises then propagates, and otherwise any failure to get
            // the key, a timeout included, is the one of the item.
            return exception;
        }

        try
        {
            return client.Cryptography.Node.PrepareNodeMove(
                signingKey,
                moveSecrets,
                targetParentSecrets,
                currentParentSecrets,
                NodeNameEncoding.GetBytes(item.CurrentName),
                NodeNameEncoding.GetBytes(item.TargetName));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return exception;
        }
    }

    private static MoveMultipleLinksItem ToApiRequest(NodeMoveItem item, FileOrFolderSecrets secrets, NodeMovePayload movePayload)
    {
        // The new media type only applies to files, and the API rejects an empty one.
        var mediaType = secrets.FileOrFolder.IsFirst && !string.IsNullOrEmpty(item.NewMediaType) ? item.NewMediaType : null;

        return new MoveMultipleLinksItem
        {
            LinkId = item.NodeUid.LinkId,
            Passphrase = movePayload.Passphrase,
            Name = movePayload.Name,
            TargetNameDigest = movePayload.TargetNameHashDigest,
            CurrentNameDigest = movePayload.CurrentNameHashDigest,
            PassphraseSignature = movePayload.PassphraseSignature,
            MediaType = mediaType,
        };
    }

    private static async ValueTask<Result<NodeMoveBatchItem, Exception>> PrepareItemWithRemoteNameDigestAsync(
        ProtonDriveClient client,
        NodeMoveBatchItem rejectedItem,
        DetailedApiResponse response,
        CancellationToken cancellationToken)
    {
        NodeMetadata metadata;

        var (request, apiRequest, isSignedAnonymously, _) = rejectedItem;

        try
        {
            metadata = await NodeOperations.GetNodeMetadataAsync(client, request.NodeUid, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return exception;
        }

        if (!metadata.Node.Name.TryGetValue(out var freshName)
            || (request.CurrentName.Length > 0 && freshName != request.CurrentName)
            || metadata.Node.ParentUid != request.CurrentParentUid)
        {
            return new NodeOutOfSyncException(request.NodeUid, response);
        }

        var retryRequest = apiRequest with { CurrentNameDigest = metadata.NameHashDigest };

        return new NodeMoveBatchItem(request, retryRequest, isSignedAnonymously, CurrentNameDigestIsLocallyComputed: false);
    }

    internal readonly record struct NodeMoveBatchItem(
        NodeMoveItem Request,
        MoveMultipleLinksItem ApiRequest,
        bool NodeIsSignedAnonymously,
        bool CurrentNameDigestIsLocallyComputed);

    private sealed class MoveBatch(int capacity)
    {
        private readonly Dictionary<LinkId, NodeMoveBatchItem> _items = new(capacity);
        private readonly List<NodeMoveBatchItem> _itemsForNextBatch = new(capacity);
        private bool? _isForAnonymouslySignedNodes;

        public IReadOnlyDictionary<LinkId, NodeMoveBatchItem> Items => _items;

        public bool? IsForAnonymouslySignedNodes => _isForAnonymouslySignedNodes;

        public bool TryAddToCurrentBatch(NodeMoveBatchItem item)
        {
            var linkId = item.Request.NodeUid.LinkId;

            if (_items.Count >= MaximumBatchSize)
            {
                return false;
            }

            if (_isForAnonymouslySignedNodes is { } batchIsForAnonymouslySignedNodes && batchIsForAnonymouslySignedNodes != item.NodeIsSignedAnonymously)
            {
                return false;
            }

            if (!_items.TryAdd(linkId, item))
            {
                return false;
            }

            _isForAnonymouslySignedNodes ??= item.NodeIsSignedAnonymously;
            return true;
        }

        public bool Remove(LinkId linkId, [NotNullWhen(true)] out NodeMoveBatchItem? item)
        {
            if (!_items.Remove(linkId, out var removedItem))
            {
                item = null;
                return false;
            }

            item = removedItem;
            return true;
        }

        public void QueueForNextBatch(NodeMoveBatchItem item)
        {
            _itemsForNextBatch.Add(item);
        }

        public void StartNextBatch()
        {
            _items.Clear();
            _isForAnonymouslySignedNodes = null;

            foreach (var itemForNextBatch in _itemsForNextBatch)
            {
                _items.Add(itemForNextBatch.Request.NodeUid.LinkId, itemForNextBatch);
                _isForAnonymouslySignedNodes ??= itemForNextBatch.NodeIsSignedAnonymously;
            }

            _itemsForNextBatch.Clear();
        }
    }
}
