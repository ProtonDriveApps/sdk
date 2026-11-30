using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Http;
using Proton.Drive.Sdk.IO;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes.Download;

internal sealed partial class RevisionReader
{
    public const int MinBlockIndex = 1;
    public const int DefaultBlockPageSize = 10;
    private static readonly TimeSpan ContentOutputWritingCancellationDelay = TimeSpan.FromMilliseconds(500);

    private readonly ProtonDriveClient _client;
    private readonly DownloadState _state;
    private readonly int _blockPageSize;
    private readonly ILogger _logger;

    public RevisionReader(
        ProtonDriveClient client,
        DownloadState state,
        int blockPageSize = DefaultBlockPageSize)
    {
        _client = client;
        _state = state;
        _blockPageSize = blockPageSize;
        _logger = client.Telemetry.GetLogger("Revision reader");
    }

    public async ValueTask ReadAsync(Stream contentOutputStream, Action<long, long?> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            await DownloadBlocks(
                contentOutputStream,
                downloaded => onProgress(downloaded, _state.ClaimedSize),
                cancellationToken).ConfigureAwait(false);

            var manifestFailureReason = await VerifyManifestAsync(cancellationToken).ConfigureAwait(false);

            if (manifestFailureReason is { } reason)
            {
                LogFailedManifestVerification(_state.Uid, reason);

                throw new CompletedDownloadManifestVerificationException(reason);
            }

            _state.SetIsCompleted();
        }
        catch (Exception ex) when (!IsResumableError(ex))
        {
            _state.IsResumable = false;
            throw;
        }
    }

    private static bool IsResumableError(Exception ex)
    {
        return ex is not DataIntegrityException
            and not ProtonApiException { TransportCode: >= StatusCodes.MinClientErrorCode and <= StatusCodes.MaxClientErrorCode }
            and not CompletedDownloadManifestVerificationException
            and not InvalidOperationException;
    }

    private async ValueTask DownloadBlocks(
        Stream contentOutputStream,
        Action<long> onProgress,
        CancellationToken cancellationToken)
    {
        var startBlockIndex = _state.GetNextBlockIndexToDownload();

        var downloadTasks = new Queue<Task<BlockDownloadResult>>(_client.DownloadQueue.Depth);

        try
        {
            await _client.DownloadQueue.StartBlockQueueingAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await foreach (var (block, _) in GetBlocksAsync(startBlockIndex, cancellationToken).ConfigureAwait(false))
                {
                    if (!_client.DownloadQueue.TryEnqueueBlock())
                    {
                        if (downloadTasks.Count > 0)
                        {
                            await WriteNextBlockToOutputAsync(downloadTasks, contentOutputStream, onProgress, cancellationToken)
                                .ConfigureAwait(false);
                        }

                        await _client.DownloadQueue.EnqueueBlockAsync(cancellationToken).ConfigureAwait(false);
                    }

                    var downloadTask = DownloadBlockAsync(block, cancellationToken);

                    downloadTasks.Enqueue(downloadTask);
                }
            }
            finally
            {
                _client.DownloadQueue.FinishBlockQueueing();
            }

            while (downloadTasks.Count > 0)
            {
                await WriteNextBlockToOutputAsync(downloadTasks, contentOutputStream, onProgress, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch when (downloadTasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(downloadTasks).ConfigureAwait(false);
            }
            catch
            {
                // Ignore exceptions because most if not all will just be cancellation-related, and we already have one to re-throw
            }
            finally
            {
                try
                {
                    foreach (var downloadTask in downloadTasks.Where(task => task.IsCompletedSuccessfully))
                    {
                        var (stream, _) = await downloadTask.ConfigureAwait(false);

                        try
                        {
                            await stream.DisposeAsync().ConfigureAwait(false);
                        }
                        catch
                        {
                            // Ignore so that the remaining buffers are disposed and the original exception is re-thrown
                        }
                    }
                }
                finally
                {
                    _client.DownloadQueue.DequeueBlocks(downloadTasks.Count);
                }
            }

            throw;
        }
    }

    private async Task WriteNextBlockToOutputAsync(
        Queue<Task<BlockDownloadResult>> downloadTasks,
        Stream outputStream,
        Action<long> onProgress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var downloadTask = downloadTasks.Dequeue();

        using var delayedCancellationTokenSource = new CancellationTokenSource();

        // We use a delayed cancellation token to give the write operation a fair chance to complete when cancellation is triggered,
        // to not leave the stream in an indeterminate state that would prevent resuming using the same stream later.
        // ReSharper disable once AccessToDisposedClosure
        await using (cancellationToken.Register(() => delayedCancellationTokenSource.CancelAfter(ContentOutputWritingCancellationDelay)))
        {
            try
            {
                var (plaintextStream, blockDigest) = await downloadTask.ConfigureAwait(false);

                try
                {
                    plaintextStream.Seek(0, SeekOrigin.Begin);
                    var initialOutputPosition = outputStream.CanSeek ? outputStream.Position : 0;

                    try
                    {
                        await plaintextStream.CopyToAsync(outputStream, delayedCancellationTokenSource.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        if (!TrySeekOutputStream(outputStream, initialOutputPosition))
                        {
                            _state.IsResumable = false;
                        }

                        throw;
                    }

                    _state.AddNumberOfBytesWritten(plaintextStream.Length);
                    _state.AddDownloadedBlockDigest(blockDigest);

                    _client.DownloadQueue.DecreaseFileRemainingBlockCount(_state.QueueToken, 1);

                    onProgress(_state.GetNumberOfBytesWritten());
                }
                finally
                {
                    await plaintextStream.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                _client.DownloadQueue.DequeueBlocks(1);
            }
        }
    }

    private bool TrySeekOutputStream(Stream stream, long position)
    {
        if (!stream.CanSeek)
        {
            return false;
        }

        try
        {
            stream.Seek(position, SeekOrigin.Begin);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Seeking output stream failed");
            return false;
        }
    }

    private async Task<BlockDownloadResult> DownloadBlockAsync(BlockDto block, CancellationToken cancellationToken)
    {
        var blockOutputStream = TransferBufferStreamProvider.GetBufferStream();

        try
        {
            var hashDigest = await _client.BlockDownloader.DownloadAsync(
                _state.Uid,
                block.Index,
                block.BareUrl,
                block.Token,
                encryptedBlock => _client.Cryptography.Revision.DecryptBlock(_state.Secrets, encryptedBlock),
                blockOutputStream,
                ct => GetBlockTransferTargetAsync(block.Index, ct),
                cancellationToken).ConfigureAwait(false);

            return new BlockDownloadResult(blockOutputStream, hashDigest);
        }
        catch
        {
            await blockOutputStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask<(string BareUrl, string Token)?> GetBlockTransferTargetAsync(int index, CancellationToken cancellationToken)
    {
        var revisionResponse = await _client.Api.Files.GetRevisionAsync(
            _state.Uid.NodeUid.VolumeId,
            _state.Uid.NodeUid.LinkId,
            _state.Uid.RevisionId,
            fromBlockIndex: index,
            pageSize: 1,
            withoutBlockUrls: false,
            cancellationToken).ConfigureAwait(false);

        var block = revisionResponse.Revision.Blocks.FirstOrDefault(b => b.Index == index);

        if (block is null)
        {
            LogMissingBlock(index, _state.Uid);

            return null;
        }

        return (block.BareUrl, block.Token);
    }

    private async IAsyncEnumerable<(BlockDto Value, bool IsLast)> GetBlocksAsync(
        int startBlockIndex,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var mustTryNextPageOfBlocks = true;
        var nextExpectedIndex = startBlockIndex;
        var outstandingBlock = default(BlockDto);
        var currentPageBlocks = new List<BlockDto>(_blockPageSize);

        // Fetch the first page of blocks starting from the desired index
        var revisionResponse = await _client.Api.Files.GetRevisionAsync(
            _state.Uid.NodeUid.VolumeId,
            _state.Uid.NodeUid.LinkId,
            _state.Uid.RevisionId,
            startBlockIndex,
            _blockPageSize,
            withoutBlockUrls: false,
            cancellationToken).ConfigureAwait(false);

        var revisionDto = revisionResponse.Revision;

        // The first block is already in the queue, so we subtract it from the first page of block results
        var initialQueueCountToSubtract = 1;

        while (mustTryNextPageOfBlocks)
        {
            currentPageBlocks.Clear();

            cancellationToken.ThrowIfCancellationRequested();

            if (revisionDto.Blocks.Count == 0)
            {
                break;
            }

            mustTryNextPageOfBlocks = revisionDto.Blocks.Count >= _blockPageSize;

            currentPageBlocks.AddRange(revisionDto.Blocks);
            currentPageBlocks.Sort((a, b) => a.Index.CompareTo(b.Index));

            _client.DownloadQueue.IncreaseFileBlockCount(_state.QueueToken, currentPageBlocks.Count - initialQueueCountToSubtract);
            initialQueueCountToSubtract = 0;

            var blocksExceptLast = currentPageBlocks.Take(currentPageBlocks.Count - 1);
            var blocksToReturn = outstandingBlock is not null ? blocksExceptLast.Prepend(outstandingBlock) : blocksExceptLast;

            outstandingBlock = currentPageBlocks[^1];
            var lastKnownIndex = outstandingBlock.Index;

            foreach (var block in blocksToReturn)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (block.Index != nextExpectedIndex)
                {
                    LogMissingBlock(block.Index, _state.Uid);

                    throw new InvalidOperationException("File contents are incomplete");
                }

                ++nextExpectedIndex;

                yield return (block, false);
            }

            if (mustTryNextPageOfBlocks)
            {
                revisionResponse =
                    await _client.Api.Files.GetRevisionAsync(
                        _state.Uid.NodeUid.VolumeId,
                        _state.Uid.NodeUid.LinkId,
                        _state.Uid.RevisionId,
                        lastKnownIndex + 1,
                        _blockPageSize,
                        false,
                        cancellationToken).ConfigureAwait(false);

                revisionDto = revisionResponse.Revision;
            }
        }

        if (outstandingBlock is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            yield return (outstandingBlock, true);
        }
    }

    private async Task<SignatureVerificationFailureReason?> VerifyManifestAsync(CancellationToken cancellationToken)
    {
        var revisionDto = _state.RevisionDto;

        // Only a revision whose manifest is signed has a signer to get the keys of.
        var signerKeys = revisionDto.ManifestSignature is not null
            ? await _client.AccountKeyProvider.GetAuthorKeysAsync(revisionDto.SignatureEmailAddress, cancellationToken).ConfigureAwait(false)
            : (AuthorKeys?)null;

        var digests = new List<ReadOnlyMemory<byte>>();

        if (revisionDto.Thumbnails is { } thumbnails)
        {
            digests.AddRange(thumbnails.OrderBy(t => t.Type).Select(x => x.HashDigest));
        }

        digests.AddRange(_state.GetDownloadedBlockDigests());

        return _client.Cryptography.Revision.VerifyRevisionManifest(
            _state.Secrets,
            digests.ToArray(),
            revisionDto.ManifestSignature,
            signerKeys);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Missing block #{BlockIndex} on revision \"{RevisionUid}\"")]
    private partial void LogMissingBlock(int blockIndex, RevisionUid revisionUid);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Manifest verification failed for revision \"{RevisionUid}\": {Reason}")]
    private partial void LogFailedManifestVerification(RevisionUid revisionUid, SignatureVerificationFailureReason reason);

    private readonly record struct BlockDownloadResult(Stream Stream, ReadOnlyMemory<byte> Sha256Digest);
}
