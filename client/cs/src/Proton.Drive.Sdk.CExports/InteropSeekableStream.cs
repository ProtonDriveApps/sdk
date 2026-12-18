using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Proton.Drive.Sdk.Nodes.Download;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropSeekableStream
{
    public static async ValueTask<IMessage> HandleGetFromFileDownloaderAsync(FileDownloaderGetSeekableStreamRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var downloader = Interop.GetFromHandle<IFileDownloader>(request.DownloaderHandle);

        var stream = await GetStreamAsync(downloader, request.CachedBlockCount, cancellationToken).ConfigureAwait(false);

        return new Int64Value { Value = Interop.AllocHandle(stream) };
    }

    public static async ValueTask<IMessage> HandleGetFromPhotosDownloaderAsync(DrivePhotosClientGetSeekableStreamRequest request)
    {
        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var downloader = Interop.GetFromHandle<IFileDownloader>(request.DownloaderHandle);

        var stream = await GetStreamAsync(downloader, request.CachedBlockCount, cancellationToken).ConfigureAwait(false);

        return new Int64Value { Value = Interop.AllocHandle(stream) };
    }

    /// <summary>Reads into the caller's buffer and returns the number of bytes read, or zero at the end of the content.</summary>
    /// <remarks>The buffer must remain valid until the read completes, including after cancellation is requested.</remarks>
    public static async ValueTask<IMessage> HandleReadAsync(SeekableStreamReadRequest request)
    {
        if (request.BufferLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "The buffer length cannot be negative");
        }

        var pointer = unchecked((nint)request.BufferPointer);
        if (pointer == 0)
        {
            throw new ArgumentNullException(nameof(request), "The buffer pointer cannot be null");
        }

        var cancellationToken = Interop.GetCancellationToken(request.CancellationTokenSourceHandle);

        var stream = Interop.GetFromHandle<Stream>(request.StreamHandle);

        using var buffer = new UnmanagedMemoryManager<byte>(pointer, request.BufferLength);

        var bytesRead = await stream.ReadAsync(buffer.Memory, cancellationToken).ConfigureAwait(false);

        return new Int32Value { Value = bytesRead };
    }

    public static IMessage HandleSeek(SeekableStreamSeekRequest request)
    {
        var stream = Interop.GetFromHandle<Stream>(request.StreamHandle);

        var origin = request.Origin switch
        {
            StreamSeekOrigin.Begin => SeekOrigin.Begin,
            StreamSeekOrigin.Current => SeekOrigin.Current,
            StreamSeekOrigin.End => SeekOrigin.End,
            _ => throw new ArgumentOutOfRangeException(nameof(request), "Unknown seek origin"),
        };

        return new Int64Value { Value = stream.Seek(request.Offset, origin) };
    }

    public static IMessage HandleGetLength(SeekableStreamGetLengthRequest request)
    {
        var stream = Interop.GetFromHandle<Stream>(request.StreamHandle);

        return new Int64Value { Value = stream.Length };
    }

    public static async ValueTask<IMessage?> HandleFreeAsync(SeekableStreamFreeRequest request)
    {
        var stream = Interop.FreeHandle<Stream>(request.StreamHandle);

        await stream.DisposeAsync().ConfigureAwait(false);

        return null;
    }

    private static ValueTask<Stream> GetStreamAsync(IFileDownloader downloader, int cachedBlockCount, CancellationToken cancellationToken)
    {
        return cachedBlockCount is 0
            ? downloader.GetSeekableStreamAsync(cancellationToken)
            : downloader.GetSeekableStreamAsync(cachedBlockCount, cancellationToken);
    }
}
