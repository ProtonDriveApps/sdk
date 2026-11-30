using System.Security.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class Sha1RevisionPlaintextHash : IRevisionPlaintextHash
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);

    public Stream GetHashingReadStream(Stream stream)
    {
        return new HashingReadStream(stream, _hash, leaveOpen: true);
    }

    public byte[] GetSha1Digest()
    {
        return _hash.GetCurrentHash();
    }

    public void Dispose()
    {
        _hash.Dispose();
    }
}
