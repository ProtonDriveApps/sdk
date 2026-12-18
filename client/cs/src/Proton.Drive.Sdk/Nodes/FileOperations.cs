using System.Runtime.CompilerServices;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;
using ThumbnailResult = Proton.Sdk.IdentifiedResult<Proton.Drive.Sdk.Nodes.RevisionUid, System.ReadOnlyMemory<byte>, System.Exception>;

namespace Proton.Drive.Sdk.Nodes;

internal static class FileOperations
{
    // Maximum number of revision IDs the back-end accepts in one request for thumbnail URLs
    public const int MaxRevisionIdsPerThumbnailRequest = 150;

    private const string NotAFileErrorMessage = "This item is not a file";

    public static async ValueTask<FileSecrets> GetSecretsAsync(ProtonDriveClient client, NodeUid uid, CancellationToken cancellationToken)
    {
        var secrets = await NodeOperations.GetSecretsAsync(client, uid, cancellationToken).ConfigureAwait(false);

        if (!secrets.FileOrFolder.TryGetFirst(out var fileSecrets))
        {
            throw new InvalidOperationException($"Node {uid} is not a file.");
        }

        return fileSecrets;
    }

    public static async IAsyncEnumerable<ThumbnailResult> EnumerateThumbnailsAsync(
        ProtonDriveClient client,
        IEnumerable<RevisionUid> revisionUids,
        ThumbnailType thumbnailType,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var apiThumbnailType = (Api.Files.ThumbnailType)(int)thumbnailType;

        // TODO: optimize parallelization for when UIDs are scattered over many volumes
        foreach (var volumeGroup in revisionUids.Distinct().GroupBy(uid => uid.NodeUid.VolumeId))
        {
            // Naive implementation: thumbnails from a batch won't start downloading until all thumbnails from the previous batch have finished downloading,
            // even if there are available download slots in the queue.
            // TODO: allow parallelization across the batch boundaries
            foreach (var batch in volumeGroup.Chunk(MaxRevisionIdsPerThumbnailRequest))
            {
                var batchThumbnails = EnumerateBatchThumbnailsAsync(client, volumeGroup.Key, batch, apiThumbnailType, cancellationToken);

                await foreach (var thumbnail in batchThumbnails.ConfigureAwait(false))
                {
                    yield return thumbnail;
                }
            }
        }
    }

    /// <summary>
    /// Requests the thumbnail URLs of a batch while loading the node data of the files whose content keys are not cached,
    /// then downloads the thumbnails.
    /// </summary>
    /// <remarks>
    /// Thumbnails of revisions whose files' content keys are cached are downloaded, and their results yielded, without waiting for the node data.
    /// If either request fails as a whole, the enumeration ends with that failure. Every task started here is cancelled and awaited before it ends.
    /// </remarks>
    private static async IAsyncEnumerable<ThumbnailResult> EnumerateBatchThumbnailsAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        IReadOnlyList<RevisionUid> revisionUids,
        Api.Files.ThumbnailType thumbnailType,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var uidsByRevisionId = new Dictionary<RevisionId, List<RevisionUid>>();

        foreach (var revisionUid in revisionUids)
        {
            if (!uidsByRevisionId.TryGetValue(revisionUid.RevisionId, out var uidsOfRevision))
            {
                uidsOfRevision = [];
                uidsByRevisionId.Add(revisionUid.RevisionId, uidsOfRevision);
            }

            uidsOfRevision.Add(revisionUid);
        }

        var cachedThumbnailSecrets = new Dictionary<NodeUid, ThumbnailDecryptionSecrets>();
        var uncachedLinkIds = new List<LinkId>();

        foreach (var nodeUid in revisionUids.Select(uid => uid.NodeUid).Distinct())
        {
            var cachedSecrets = await client.Cache.TryGetNodeAsync(nodeUid, cancellationToken).ConfigureAwait(false);

            if (cachedSecrets is not null
                && cachedSecrets.FileOrFolder.TryGetFirst(out var cachedFileSecrets)
                && client.Cryptography.Revision.TryGetThumbnailDecryptionSecrets(cachedFileSecrets, out var thumbnailSecrets))
            {
                cachedThumbnailSecrets.Add(nodeUid, thumbnailSecrets);
            }
            else
            {
                uncachedLinkIds.Add(nodeUid.LinkId);
            }
        }

        using var cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var linkedCancellationToken = cancellationTokenSource.Token;

        Task<RevisionThumbnailListResponse>? urlTask = null;
        Task<Dictionary<LinkId, Result<NodeMetadata, Exception>>>? nodeDataTask = null;
        var downloadTasks = new Queue<Task<ThumbnailResult>>();

        try
        {
            urlTask = client.Api.Files.GetRevisionThumbnailBlocksAsync(volumeId, uidsByRevisionId.Keys, thumbnailType, linkedCancellationToken).AsTask();

            if (uncachedLinkIds.Count > 0)
            {
                nodeDataTask = LoadNodeMetadataAsync(client, volumeId, uncachedLinkIds, linkedCancellationToken);

                await Task.WhenAny(urlTask, nodeDataTask).ConfigureAwait(false);

                if (!urlTask.IsCompleted)
                {
                    // Throws if the node data request failed, without waiting for the URL request
                    await nodeDataTask.ConfigureAwait(false);
                }
            }

            var response = await urlTask.ConfigureAwait(false);

            var completedUids = new HashSet<RevisionUid>();
            var uncachedBlocks = new Dictionary<RevisionUid, RevisionThumbnailBlock>();

            foreach (var error in response.Errors)
            {
                if (!uidsByRevisionId.TryGetValue(error.RevisionId, out var uidsOfRevision))
                {
                    continue;
                }

                foreach (var revisionUid in uidsOfRevision.Where(completedUids.Add))
                {
                    Exception thumbnailException = error.Code == DriveApiResponseCodes.DoesNotExist
                        ? new ThumbnailNotFoundException(revisionUid, error.Error)
                        : new ProtonApiException(error.Error, transportCode: null, error.Code);

                    yield return new ThumbnailResult(revisionUid, thumbnailException);
                }
            }

            foreach (var block in response.Blocks)
            {
                if (!uidsByRevisionId.TryGetValue(block.RevisionId, out var uidsOfRevision))
                {
                    continue;
                }

                foreach (var revisionUid in uidsOfRevision)
                {
                    if (completedUids.Contains(revisionUid))
                    {
                        continue;
                    }

                    if (!cachedThumbnailSecrets.TryGetValue(revisionUid.NodeUid, out var thumbnailSecrets))
                    {
                        uncachedBlocks.TryAdd(revisionUid, block);
                        continue;
                    }

                    completedUids.Add(revisionUid);

                    var completedThumbnails = EnqueueDownloadAsync(client, downloadTasks, revisionUid, block, thumbnailSecrets, linkedCancellationToken);

                    await foreach (var thumbnail in completedThumbnails.ConfigureAwait(false))
                    {
                        yield return thumbnail;
                    }
                }
            }

            if (nodeDataTask is not null)
            {
                while (!nodeDataTask.IsCompleted && downloadTasks.TryPeek(out var oldestDownloadTask))
                {
                    var completedTask = await Task.WhenAny(nodeDataTask, oldestDownloadTask).ConfigureAwait(false);

                    if (completedTask == oldestDownloadTask)
                    {
                        yield return await downloadTasks.Dequeue().ConfigureAwait(false);
                    }
                }

                var nodeResults = await nodeDataTask.ConfigureAwait(false);

                foreach (var revisionUid in revisionUids.Where(uid => !cachedThumbnailSecrets.ContainsKey(uid.NodeUid) && !completedUids.Contains(uid)))
                {
                    var nodeUid = revisionUid.NodeUid;

                    if (!nodeResults.TryGetValue(nodeUid.LinkId, out var nodeResult))
                    {
                        nodeResult = new NodeNotFoundException(nodeUid);
                    }

                    if (!nodeResult.TryGetValueElseError(out var metadata, out var exception))
                    {
                        completedUids.Add(revisionUid);
                        yield return new ThumbnailResult(revisionUid, exception);
                        continue;
                    }

                    if (!metadata.TryGetFileElseFolder(out _, out var fileSecrets, out _, out _))
                    {
                        completedUids.Add(revisionUid);
                        yield return new ThumbnailResult(revisionUid, new InvalidNodeTypeException(NotAFileErrorMessage));
                        continue;
                    }

                    if (!client.Cryptography.Revision.TryGetThumbnailDecryptionSecrets(fileSecrets, out var thumbnailSecrets))
                    {
                        completedUids.Add(revisionUid);
                        yield return new ThumbnailResult(revisionUid, new ProtonDriveException($"Content key not available for file {nodeUid}"));
                        continue;
                    }

                    if (!uncachedBlocks.TryGetValue(revisionUid, out var block))
                    {
                        continue;
                    }

                    completedUids.Add(revisionUid);

                    var completedThumbnails = EnqueueDownloadAsync(client, downloadTasks, revisionUid, block, thumbnailSecrets, linkedCancellationToken);

                    await foreach (var thumbnail in completedThumbnails.ConfigureAwait(false))
                    {
                        yield return thumbnail;
                    }
                }
            }

            while (downloadTasks.TryDequeue(out var downloadTask))
            {
                yield return await downloadTask.ConfigureAwait(false);
            }

            foreach (var revisionUid in revisionUids.Where(uid => !completedUids.Contains(uid)))
            {
                yield return new ThumbnailResult(revisionUid, new ThumbnailNotFoundException(revisionUid, "Image preview not found"));
            }
        }
        finally
        {
            await cancellationTokenSource.CancelAsync().ConfigureAwait(false);

            var startedTasks = new List<Task>(downloadTasks);

            if (urlTask is not null)
            {
                startedTasks.Add(urlTask);
            }

            if (nodeDataTask is not null)
            {
                startedTasks.Add(nodeDataTask);
            }

            try
            {
                await Task.WhenAll(startedTasks).ConfigureAwait(false);
            }
            catch
            {
                // Ignore exceptions because the enumeration is over: either a failure was already thrown, or the remaining tasks were cancelled
            }
        }
    }

    /// <summary>
    /// Starts the download of a thumbnail once a download slot is free, yielding the oldest download's result if that is needed to free a slot.
    /// </summary>
    private static async IAsyncEnumerable<ThumbnailResult> EnqueueDownloadAsync(
        ProtonDriveClient client,
        Queue<Task<ThumbnailResult>> downloadTasks,
        RevisionUid revisionUid,
        RevisionThumbnailBlock block,
        ThumbnailDecryptionSecrets thumbnailSecrets,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!client.ThumbnailDownloadQueue.TryEnqueueBlock())
        {
            if (downloadTasks.Count > 0)
            {
                yield return await downloadTasks.Dequeue().ConfigureAwait(false);
            }

            await client.ThumbnailDownloadQueue.EnqueueBlockAsync(cancellationToken).ConfigureAwait(false);
        }

        downloadTasks.Enqueue(DownloadThumbnailAsync(client, revisionUid, block, thumbnailSecrets, cancellationToken));
    }

    private static async Task<ThumbnailResult> DownloadThumbnailAsync(
        ProtonDriveClient client,
        RevisionUid revisionUid,
        RevisionThumbnailBlock block,
        ThumbnailDecryptionSecrets thumbnailSecrets,
        CancellationToken cancellationToken)
    {
        const int initialBufferLength = 64 * 1024;

        try
        {
            var outputStream = new MemoryStream(initialBufferLength);
            await using (outputStream.ConfigureAwait(false))
            {
                await client.ThumbnailBlockDownloader.DownloadAsync(
                    revisionUid,
                    index: 0,
                    block.BareUrl,
                    block.Token,
                    encryptedBlock => client.Cryptography.Revision.DecryptThumbnail(thumbnailSecrets, encryptedBlock),
                    outputStream,
                    refreshTransferTargetAsync: null,
                    cancellationToken).ConfigureAwait(false);

                var thumbnailData = outputStream.TryGetBuffer(out var outputBuffer) ? outputBuffer : outputStream.ToArray();

                return new ThumbnailResult(revisionUid, (ReadOnlyMemory<byte>)thumbnailData);
            }
        }
        catch (Exception ex)
        {
            return new ThumbnailResult(revisionUid, ex);
        }
        finally
        {
            client.ThumbnailDownloadQueue.DequeueBlocks(1);
        }
    }

    private static async Task<Dictionary<LinkId, Result<NodeMetadata, Exception>>> LoadNodeMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        IEnumerable<LinkId> linkIds,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<LinkId, Result<NodeMetadata, Exception>>();

        var nodeResults = client.NodeProvider.EnumerateNodeMetadataAsync(volumeId, linkIds, cancellationToken).ConfigureAwait(false);

        await foreach (var (linkId, result) in nodeResults)
        {
            results[linkId] = result;
        }

        return results;
    }
}
