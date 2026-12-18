using Microsoft.Extensions.Logging;
using Microsoft.IO;

namespace Proton.Drive.Sdk.Nodes.Download;

/// <summary>Downloads one block of a revision and transfers ownership of its decrypted content stream.</summary>
internal sealed partial class BlockContentReader(ProtonDriveClient client, DownloadState state)
{
    private readonly ILogger _logger = client.Telemetry.GetLogger("Block content reader");

    public async ValueTask<RecyclableMemoryStream> ReadBlockAsync(int index, int expectedPlaintextSize, CancellationToken cancellationToken)
    {
        if (!client.DownloadQueue.TryEnqueueBlock())
        {
            await client.DownloadQueue.EnqueueBlockAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var target = await BlockTransferTargets.GetAsync(client, state.Uid, index, cancellationToken).ConfigureAwait(false);

            if (target is null)
            {
                LogMissingBlock(index, state.Uid);

                throw new SeekingNotSupportedException();
            }

            var output = ProtonDriveClient.MemoryStreamManager.GetStream(nameof(BlockContentReader));

            try
            {
                await client.BlockDownloader.DownloadAsync(
                    state.Uid,
                    index,
                    target.Value.BareUrl,
                    target.Value.Token,
                    encryptedBlock => client.Cryptography.Revision.DecryptBlock(state.Secrets, encryptedBlock),
                    output,
                    ct => BlockTransferTargets.GetAsync(client, state.Uid, index, ct),
                    cancellationToken,
                    expectedPlaintextSize).ConfigureAwait(false);

                // A retried download starts again from the beginning of the stream and may be shorter than the failed attempt.
                output.SetLength(output.Position);

                return output;
            }
            catch
            {
                await output.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            client.DownloadQueue.DequeueBlocks(1);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Missing block #{BlockIndex} on revision \"{RevisionUid}\"")]
    private partial void LogMissingBlock(int blockIndex, RevisionUid revisionUid);
}
