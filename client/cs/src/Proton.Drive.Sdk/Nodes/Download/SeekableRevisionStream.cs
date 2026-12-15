using System.Buffers;
using Microsoft.IO;

namespace Proton.Drive.Sdk.Nodes.Download;

/// <summary>
/// A read-only, seekable view of a revision's decrypted content. Only the blocks that are read are downloaded, one at a time, and the
/// last few are kept so that reading on within a block does not download it again. Reads, seeks and disposal are serialized, so a
/// seek during a read waits for it, and the read returns data from the position it started at.
/// </summary>
/// <remarks>
/// The content's authenticity is not checked: blocks are only decrypted, and neither their signatures nor the file's signed manifest
/// are verified. Download the whole file for verified content.
/// </remarks>
internal sealed class SeekableRevisionStream : Stream
{
    public const int DefaultCachedBlockCount = 2;
    public const int MaxCachedBlockCount = 16;

    private readonly BlockLayout _layout;
    private readonly Func<int, CancellationToken, ValueTask<RecyclableMemoryStream>> _readBlockAsync;
    private readonly int _cachedBlockCount;
    private readonly LinkedList<(int Index, RecyclableMemoryStream Content)> _cachedBlocks = [];

    // Held for the whole of a read and by Seek, so the position and the cache never change under a read in flight.
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _disposal = new();

    private long _position;
    private volatile bool _isDisposed;

    public SeekableRevisionStream(
        BlockLayout layout,
        Func<int, CancellationToken, ValueTask<RecyclableMemoryStream>> readBlockAsync,
        int cachedBlockCount = DefaultCachedBlockCount)
    {
        CheckCachedBlockCount(cachedBlockCount);

        _layout = layout;
        _readBlockAsync = readBlockAsync;
        _cachedBlockCount = cachedBlockCount;
    }

    public override bool CanRead => !_isDisposed;
    public override bool CanSeek => !_isDisposed;
    public override bool CanWrite => false;
    public override long Length => _layout.Length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public static void CheckCachedBlockCount(int cachedBlockCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cachedBlockCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cachedBlockCount, MaxCachedBlockCount);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        _lock.Wait(_disposal.Token);

        try
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);

            var newPosition = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };

            if (newPosition < 0)
            {
                throw new IOException("Cannot move before the start of the file");
            }

            _position = newPosition;

            return _position;
        }
        finally
        {
            _lock.Release();
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposal.Token);
        cancellationToken = linked.Token;

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);

            if (buffer.IsEmpty || !_layout.TryLocate(_position, out var blockIndex, out var offsetInBlock))
            {
                return 0;
            }

            var block = await GetBlockAsync(blockIndex, cancellationToken).ConfigureAwait(false);

            var count = (int)Math.Min(buffer.Length, block.Length - offsetInBlock);

            block.GetReadOnlySequence().Slice(offsetInBlock, count).CopyTo(buffer.Span);

            _position += count;

            return count;
        }
        finally
        {
            ClearCacheIfDisposed();
            _lock.Release();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return ReadAsync(buffer.AsMemory(offset, count), _disposal.Token).AsTask().GetAwaiter().GetResult();
    }

    public override int Read(Span<byte> buffer)
    {
        var bytes = new byte[buffer.Length];
        var count = ReadAsync(bytes, _disposal.Token).AsTask().GetAwaiter().GetResult();

        bytes.AsSpan(0, count).CopyTo(buffer);

        return count;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // Never waits for a read in flight: it is cancelled and clears the cache when it lets go of the lock.
    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _disposal.Cancel();

            if (_lock.Wait(0, CancellationToken.None))
            {
                try
                {
                    ClearCacheIfDisposed();
                }
                finally
                {
                    _lock.Release();
                }
            }

            _disposal.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ClearCacheIfDisposed()
    {
        if (_isDisposed)
        {
            foreach (var block in _cachedBlocks)
            {
                block.Content.Dispose();
            }

            _cachedBlocks.Clear();
        }
    }

    private async ValueTask<RecyclableMemoryStream> GetBlockAsync(int blockIndex, CancellationToken cancellationToken)
    {
        for (var node = _cachedBlocks.First; node is not null; node = node.Next)
        {
            if (node.Value.Index == blockIndex)
            {
                _cachedBlocks.Remove(node);
                _cachedBlocks.AddFirst(node);

                return node.Value.Content;
            }
        }

        var content = await _readBlockAsync(blockIndex, cancellationToken).ConfigureAwait(false);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (content.Length != _layout.GetBlockSize(blockIndex))
            {
                throw new SeekingNotSupportedException("A block does not have the size the file's block sizes give. Download the whole file instead.");
            }

            _cachedBlocks.AddFirst((blockIndex, content));
        }
        catch
        {
            await content.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        while (_cachedBlocks.Count > _cachedBlockCount && _cachedBlocks.Last is { } last)
        {
            _cachedBlocks.RemoveLast();
            await last.Value.Content.DisposeAsync().ConfigureAwait(false);
        }

        return content;
    }
}
