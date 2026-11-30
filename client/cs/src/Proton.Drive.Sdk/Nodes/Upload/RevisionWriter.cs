using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Http;
using Proton.Drive.Sdk.IO;
using Proton.Drive.Sdk.Serialization;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes.Upload;

internal sealed partial class RevisionWriter
{
    public const int DefaultBlockSize = 1 << 22; // 4 MiB
    private static readonly TimeSpan SourceReadingCancellationDelay = TimeSpan.FromMilliseconds(500);

    private readonly ProtonDriveClient _client;
    private readonly RevisionDraft _draft;
    private readonly long _queueToken;
    private readonly ILogger _logger;

    private readonly int _targetBlockSize;

    internal RevisionWriter(
        ProtonDriveClient client,
        RevisionDraft draft,
        long queueToken,
        int targetBlockSize = DefaultBlockSize)
    {
        _client = client;
        _draft = draft;
        _queueToken = queueToken;
        _targetBlockSize = targetBlockSize;
        _logger = client.Telemetry.GetLogger("Revision writer");
    }

    public async ValueTask<UploadResult> WriteAsync(
        Stream contentStream,
        Lazy<ReadOnlyMemory<byte>>? expectedSha1,
        IEnumerable<Thumbnail> thumbnails,
        FileUploadMetadata metadata,
        Action<long>? onProgress,
        CancellationToken cancellationToken)
    {
        try
        {
            var signingEmailAddress = _draft.MembershipAddress.EmailAddress;

            var expectedThumbnailBlockCount = await UploadBlocksAsync(contentStream, thumbnails, onProgress, cancellationToken).ConfigureAwait(false);

            var sha1Digest = _draft.PlaintextHash.GetSha1Digest();

            var request = await CreateRevisionUpdateRequestAsync(
                metadata,
                expectedThumbnailBlockCount,
                expectedSha1,
                sha1Digest,
                signingEmailAddress,
                cancellationToken).ConfigureAwait(false);

            LogSealingRevision(_draft.Uid);

            var result = await _draft.CommitAsync(request, sha1Digest, cancellationToken).ConfigureAwait(false);

            LogRevisionSealed(_draft.Uid);

            return result;
        }
        catch (Exception ex) when (!IsResumableError(ex))
        {
            _draft.IsResumable = false;
            throw;
        }
    }

    private static bool IsResumableError(Exception ex)
    {
        return ex is not ProtonApiException { TransportCode: >= StatusCodes.MinClientErrorCode and <= StatusCodes.MaxClientErrorCode }
            and not NodeWithSameNameExistsException
            and not IntegrityException
            and not InvalidOperationException;
    }

    private async ValueTask<int> UploadBlocksAsync(
        Stream contentStream,
        IEnumerable<Thumbnail> thumbnails,
        Action<long>? onProgress,
        CancellationToken cancellationToken)
    {
        int expectedThumbnailBlockCount;
        var hashingContentStream = _draft.PlaintextHash.GetHashingReadStream(contentStream);

        await using (hashingContentStream.ConfigureAwait(false))
        {
            var uploadTasks = new Queue<Task<BlockUploadResult>>(_client.UploadQueue.Depth);

            try
            {
                await _client.UploadQueue.StartBlockQueueingAsync(cancellationToken).ConfigureAwait(false);

                try
                {
                    expectedThumbnailBlockCount = await UploadThumbnailBlocksAsync(thumbnails, uploadTasks, cancellationToken).ConfigureAwait(false);

                    await UploadContentBlocksAsync(onProgress, hashingContentStream, uploadTasks, expectedThumbnailBlockCount, cancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    _client.UploadQueue.FinishBlockQueueing();
                }

                while (uploadTasks.TryDequeue(out var uploadTask))
                {
                    await uploadTask.ConfigureAwait(false);
                }
            }
            catch when (uploadTasks.Count > 0)
            {
                foreach (var uploadTask in uploadTasks)
                {
                    try
                    {
                        await uploadTask.ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore exceptions because most if not all will just be cancellation-related, and we already have one to re-throw
                    }
                }

                throw;
            }
        }

        return expectedThumbnailBlockCount;
    }

    private async ValueTask<RevisionUpdateRequest> CreateRevisionUpdateRequestAsync(
        FileUploadMetadata metadata,
        int expectedThumbnailBlockCount,
        Lazy<ReadOnlyMemory<byte>>? expectedSha1,
        byte[] sha1Digest,
        string signingEmailAddress,
        CancellationToken cancellationToken)
    {
        var photoMetadata = metadata as PhotosFileUploadMetadata;

        // The draft of a new file knows the hash key of its parent folder, but the file of the draft of a new revision has to be
        // looked up for it, which a photo needs for the hash of its content.
        NodeCreationSecrets? parentSecrets = null;

        if (photoMetadata is not null && !_draft.IsForNewFile)
        {
            parentSecrets = await GetParentSecretsAsync(cancellationToken).ConfigureAwait(false);
        }

        var blockDigests = ArrayPool<ReadOnlyMemory<byte>>.Shared.Rent(_draft.OrderedThumbnailUploadResults.Count + _draft.OrderedContentBlockStates.Count);
        var blockDigestCount = 0;

        try
        {
            var contentBlockSizes = new List<int>(_draft.OrderedContentBlockStates.Count);
            var uploadedContentSize = 0L;

            var contentBlockUploadResults = _draft.OrderedContentBlockStates
                .Select((blockState, i) =>
                {
                    var blockNumber = i + 1;

                    return blockState.TryGetSecond(out var uploadResult)
                        ? (Number: blockNumber, Value: uploadResult)
                        : throw new MissingContentBlockIntegrityException(blockNumber);
                });

            var blockUploadResults = _draft.OrderedThumbnailUploadResults.Select(x => (Number: 0, Value: x)).Concat(contentBlockUploadResults);

            foreach (var (blockNumber, blockUploadResult) in blockUploadResults)
            {
                var (plaintextSize, _, sha256Digest) = blockUploadResult;

                blockDigests[blockDigestCount] = sha256Digest;
                ++blockDigestCount;

                if (blockNumber == 0)
                {
                    // Not a content block
                    continue;
                }

                contentBlockSizes.Add(plaintextSize);
                uploadedContentSize += plaintextSize;
            }

            if (uploadedContentSize != _draft.IntendedUploadSize)
            {
                throw new ContentSizeMismatchIntegrityException(
                    uploadedSize: uploadedContentSize,
                    expectedSize: _draft.IntendedUploadSize);
            }

            if (expectedThumbnailBlockCount != _draft.OrderedThumbnailUploadResults.Count)
            {
                throw new ThumbnailCountMismatchIntegrityException(
                    uploadedBlockCount: _draft.OrderedThumbnailUploadResults.Count,
                    expectedBlockCount: expectedThumbnailBlockCount);
            }

            var checksumVerified = false;
            if (expectedSha1 is not null)
            {
                if (!expectedSha1.Value.Span.SequenceEqual(sha1Digest))
                {
                    throw new ChecksumMismatchIntegrityException(
                        actualChecksum: sha1Digest,
                        expectedChecksum: expectedSha1.Value.ToArray());
                }

                checksumVerified = true;
            }

            var extendedAttributes = new ExtendedAttributes
            {
                Common = new CommonExtendedAttributes
                {
                    Size = uploadedContentSize,
                    ModificationTime = metadata.LastModificationTime,
                    BlockSizes = contentBlockSizes,
                    Digests = new FileContentDigestsDto { Sha1 = sha1Digest },
                },
                AdditionalMetadata = metadata.AdditionalMetadata?.ToDictionary(x => x.Name, x => x.Value),
            };

            var extendedAttributesUtf8Bytes = JsonSerializer.SerializeToUtf8Bytes(extendedAttributes, DriveApiSerializerContext.Default.ExtendedAttributes);

            var revisionCommitPayload = _client.Cryptography.Revision.PrepareRevisionCommit(
                _draft.Secrets,
                parentSecrets,
                isPhoto: photoMetadata is not null,
                blockDigests.AsMemory(0, blockDigestCount),
                extendedAttributesUtf8Bytes,
                sha1Digest);

            var request = new RevisionUpdateRequest
            {
                ManifestSignature = revisionCommitPayload.ManifestSignature,
                ChecksumVerified = checksumVerified,
                SignatureEmailAddress = signingEmailAddress,
                ExtendedAttributes = revisionCommitPayload.ExtendedAttributes,
            };

            if (photoMetadata is not null && revisionCommitPayload.PhotoContentHash is { } photoContentHash)
            {
                var captureTime = photoMetadata.CaptureTime ?? photoMetadata.LastModificationTime ?? DateTime.UtcNow;

                request.PhotosAttributes = new PhotosAttributesDto
                {
                    CaptureTime = captureTime.UtcDateTime,
                    ContentHashDigest = photoContentHash,
                    MainPhotoLinkId = photoMetadata.MainPhotoUid?.LinkId,
                    Tags = photoMetadata.Tags?.ToHashSet() ?? [],
                };
            }

            return request;
        }
        finally
        {
            ArrayPool<ReadOnlyMemory<byte>>.Shared.Return(blockDigests, clearArray: true);
        }
    }

    private async ValueTask<NodeCreationSecrets> GetParentSecretsAsync(CancellationToken cancellationToken)
    {
        var (node, _, _, _) = await NodeOperations.GetNodeMetadataAsync(_client, _draft.RequireUid().NodeUid, cancellationToken).ConfigureAwait(false);

        if (node.ParentUid is not { } parentUid)
        {
            throw new InvalidOperationException("Root node does not have a parent folder");
        }

        return await FolderOperations.GetSecretsToCreateChildAsync(_client, parentUid, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<BlockUploadResult> UploadContentBlockAsync(
        int blockNumber,
        BlockUploadPlainData plainData,
        Action<long>? onBlockProgress,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _draft.UploadContentBlockAsync(blockNumber, plainData, onBlockProgress, cancellationToken)
                .ConfigureAwait(false);

            _draft.SetContentBlockUploadResult(blockNumber, result);

            await plainData.DisposeAsync().ConfigureAwait(false);

            ReleaseTransferredBlocks(1);

            return result;
        }
        finally
        {
            _client.UploadQueue.DequeueBlocks(1);
        }
    }

    private async ValueTask<int> UploadThumbnailBlocksAsync(
        IEnumerable<Thumbnail> thumbnails,
        Queue<Task<BlockUploadResult>> uploadTasks,
        CancellationToken cancellationToken)
    {
        var blockCount = 0;

        foreach (var thumbnail in thumbnails)
        {
            ++blockCount;

            if (_draft.ThumbnailBlockWasAlreadyUploaded(thumbnail.Type))
            {
                continue;
            }

            await WaitForUploadSlotAsync(uploadTasks, cancellationToken).ConfigureAwait(false);

            var uploadTask = UploadThumbnailBlockAsync(thumbnail, cancellationToken).AsTask();

            uploadTasks.Enqueue(uploadTask);
        }

        return blockCount;
    }

    private async ValueTask<BlockUploadResult> UploadThumbnailBlockAsync(Thumbnail thumbnail, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _draft.UploadThumbnailBlockAsync(thumbnail, cancellationToken).ConfigureAwait(false);

            _draft.SetThumbnailUploadResult(thumbnail.Type, result);

            ReleaseTransferredBlocks(1);

            return result;
        }
        finally
        {
            _client.UploadQueue.DequeueBlocks(1);
        }
    }

    private async ValueTask UploadContentBlocksAsync(
        Action<long>? onProgress,
        Stream hashingContentStream,
        Queue<Task<BlockUploadResult>> uploadTasks,
        int expectedThumbnailBlockCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var delayedCancellationTokenSource = new CancellationTokenSource();

        // We use a delayed cancellation token to give the read operation a fair chance to complete when cancellation is triggered,
        // to not leave the stream in an indeterminate state that would prevent resuming using the same stream later.
        // ReSharper disable once AccessToDisposedClosure
        await using (cancellationToken.Register(() => delayedCancellationTokenSource.CancelAfter(SourceReadingCancellationDelay)))
        {
            int? currentBlockNumber = null;

            while (
                await TryGetNextContentBlockPlainDataAsync(
                    currentBlockNumber,
                    hashingContentStream,
                    DriveCryptography.MaxPlainDataVerificationLength,
                    delayedCancellationTokenSource.Token).ConfigureAwait(false) is var (newBlockNumber, plainData))
            {
                cancellationToken.ThrowIfCancellationRequested();

                currentBlockNumber = newBlockNumber;

                EnsureReservedBlockCount(currentBlockNumber.Value + expectedThumbnailBlockCount);

                // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                await WaitForUploadSlotAsync(uploadTasks, cancellationToken).ConfigureAwait(false);

                var onBlockProgress = onProgress is not null
                    ? progress =>
                    {
                        _draft.NumberOfPlainBytesDone += progress;
                        onProgress(_draft.NumberOfPlainBytesDone);
                    }
                : default(Action<long>?);

                // ReSharper disable once PossiblyMistakenUseOfCancellationToken
                var uploadTask = UploadContentBlockAsync(currentBlockNumber.Value, plainData, onBlockProgress, cancellationToken).AsTask();

                uploadTasks.Enqueue(uploadTask);
            }
        }
    }

    private async ValueTask<(int BlockNumber, BlockUploadPlainData PlainData)?> TryGetNextContentBlockPlainDataAsync(
        int? currentBlockNumber,
        Stream contentStream,
        int prefixLength,
        CancellationToken cancellationToken)
    {
        if (_draft.TryGetNextContentBlockPlainData(currentBlockNumber, out var result))
        {
            result.Value.PlainData.Stream.Seek(0, SeekOrigin.Begin);
            return result;
        }

        currentBlockNumber = _draft.GetNewContentBlockNumber();

        var plainDataPrefixBuffer = ArrayPool<byte>.Shared.Rent(prefixLength);
        try
        {
            var plainDataStream = TransferBufferStreamProvider.GetBufferStream();

            try
            {
                var bytesCopied = await contentStream.PartiallyCopyToAsync(
                    plainDataStream,
                    _targetBlockSize,
                    plainDataPrefixBuffer,
                    cancellationToken).ConfigureAwait(false);

                if (bytesCopied == 0)
                {
                    await plainDataStream.DisposeAsync().ConfigureAwait(false);
                    ArrayPool<byte>.Shared.Return(plainDataPrefixBuffer);
                    return null;
                }

                plainDataStream.Seek(0, SeekOrigin.Begin);

                var plainData = new BlockUploadPlainData(plainDataStream, plainDataPrefixBuffer);

                _draft.SetContentBlockPlainData(currentBlockNumber.Value, plainData);

                return (currentBlockNumber.Value, plainData);
            }
            catch
            {
                // TODO: Seek the content stream and allow resuming the upload. Currently, the HashingReadStream prevents seeking.
                _draft.IsResumable = false;

                await plainDataStream.DisposeAsync().ConfigureAwait(false);

                throw;
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(plainDataPrefixBuffer);
            throw;
        }
    }

    private async ValueTask WaitForUploadSlotAsync(Queue<Task<BlockUploadResult>> uploadTasks, CancellationToken cancellationToken)
    {
        if (!_client.UploadQueue.TryEnqueueBlock())
        {
            if (uploadTasks.TryDequeue(out var uploadTask))
            {
                await uploadTask.ConfigureAwait(false);
            }

            await _client.UploadQueue.EnqueueBlockAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void EnsureReservedBlockCount(int minimumTotal)
    {
        if (!_draft.IsSmallUpload)
        {
            _client.UploadQueue.ApplyFileMinimumTotalBlockCount(_queueToken, minimumTotal);
        }
    }

    private void ReleaseTransferredBlocks(int count)
    {
        if (!_draft.IsSmallUpload)
        {
            _client.UploadQueue.DecreaseFileRemainingBlockCount(_queueToken, count);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Sealing revision \"{RevisionUid}\"")]
    private partial void LogSealingRevision(RevisionUid? revisionUid);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Revision \"{RevisionUid}\" sealed")]
    private partial void LogRevisionSealed(RevisionUid? revisionUid);
}
