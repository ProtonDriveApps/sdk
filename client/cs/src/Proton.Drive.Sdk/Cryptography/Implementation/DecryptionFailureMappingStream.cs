using System.Security.Cryptography;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes.Download;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Decorates the decrypting stream of the library so that its failures to decrypt reach business code as
/// <see cref="FileContentsDecryptionException"/>. Any other exception, such as a failure of the encrypted stream or a cancellation,
/// propagates unchanged. It does not dispose the encrypted stream.
/// </summary>
internal sealed class DecryptionFailureMappingStream : Stream
{
    private readonly Stream _decryptingStream;
    private bool _isDisposed;

    private DecryptionFailureMappingStream(Stream decryptingStream)
    {
        _decryptingStream = decryptingStream;
    }

    public override bool CanRead => !_isDisposed;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public static DecryptionFailureMappingStream Open(PgpSessionKey contentKey, Stream encryptedStream)
    {
        try
        {
            return new DecryptionFailureMappingStream(contentKey.OpenDecryptingStream(encryptedStream));
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        try
        {
            return _decryptingStream.Read(buffer, offset, count);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override int Read(Span<byte> buffer)
    {
        try
        {
            return _decryptingStream.Read(buffer);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        try
        {
            return await _decryptingStream.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _decryptingStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override void CopyTo(Stream destination, int bufferSize)
    {
        try
        {
            _decryptingStream.CopyTo(destination, bufferSize);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
    {
        try
        {
            await _decryptingStream.CopyToAsync(destination, bufferSize, cancellationToken).ConfigureAwait(false);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

#pragma warning disable CA2215 // Dispose methods should call base class dispose
    public override async ValueTask DisposeAsync()
#pragma warning restore CA2215 // Dispose methods should call base class dispose
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;

        try
        {
            await _decryptingStream.DisposeAsync().ConfigureAwait(false);
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing || _isDisposed)
        {
            return;
        }

        _isDisposed = true;

        try
        {
            _decryptingStream.Dispose();
        }
        catch (CryptographicException e)
        {
            throw new FileContentsDecryptionException(e);
        }
    }
}
