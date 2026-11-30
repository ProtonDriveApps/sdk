using System.Security.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class Sha256BlockCiphertextHash : IBlockCiphertextHash
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public Stream GetHashingReadStream(Stream stream)
    {
        return new HashingReadStream(stream, _hash, leaveOpen: true);
    }

    public byte[] GetSha256Digest()
    {
        return _hash.GetCurrentHash();
    }

    public void Dispose()
    {
        _hash.Dispose();
    }
}
