namespace Proton.Drive.Sdk.Nodes.Download;

public interface IFileDownloader : IDisposable
{
    DownloadController DownloadToStream(Stream contentOutputStream, Action<long, long?> onProgress, CancellationToken cancellationToken);

    DownloadController DownloadToFile(string filePath, Action<long, long?> onProgress, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a read-only, seekable stream of the file's content for playing a video or reading part of a file without downloading all of it.
    /// Only the blocks that are read are downloaded, nothing is read ahead, and the last 2 decrypted blocks are kept.
    /// </summary>
    /// <remarks>
    /// The stream does not check the authenticity of the content: blocks are only decrypted, and neither their signatures nor the file's
    /// signed manifest are verified. Use <see cref="DownloadToStream"/> for verified content. Reads and seeks on the stream are serialized, and disposing it cancels a read in flight.
    /// A read writes into the supplied buffer and can return fewer bytes than requested at a block boundary.
    /// A read into a non-empty buffer returns zero at the end of the content.
    /// The block sizes come from the file's encrypted attributes. As for the claimed size of a whole-file download, their signature is not checked;
    /// if the attributes cannot be read at all, the exception below carries the cause.
    /// Reading from the stream throws <see cref="SeekingNotSupportedException"/> if a requested block is unavailable or its size does not match the block sizes.
    /// </remarks>
    /// <exception cref="SeekingNotSupportedException">The file has no readable block sizes needed to seek.</exception>
    ValueTask<Stream> GetSeekableStreamAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Same as <see cref="GetSeekableStreamAsync(CancellationToken)"/>, keeping the last <paramref name="cachedBlockCount"/> decrypted blocks
    /// instead of 2. A player that reads from several places of a file at once, such as a movie with subtitles stored apart from its frames,
    /// can keep more blocks so that it does not download them again. Each block usually takes 4 MiB of memory.
    /// </summary>
    /// <param name="cachedBlockCount">How many decrypted blocks to keep, from 1 to 16.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="cachedBlockCount"/> is below 1 or above 16.</exception>
    /// <exception cref="SeekingNotSupportedException">The file has no readable block sizes needed to seek.</exception>
    ValueTask<Stream> GetSeekableStreamAsync(int cachedBlockCount, CancellationToken cancellationToken);
}
