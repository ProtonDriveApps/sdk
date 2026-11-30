namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// A hash of the plaintext content of a revision, which hashes the content as it is read and gives the SHA-1 digest of what was read so far.
/// It is not a security mechanism: the digest is a claimed property of the content that clients compare. Whoever creates it disposes it.
/// </summary>
internal interface IRevisionPlaintextHash : IDisposable
{
    /// <summary>
    /// Gives a stream that reads from the given one and adds everything read to the hash. Disposing the returned stream does not dispose the given one.
    /// </summary>
    Stream GetHashingReadStream(Stream stream);

    /// <summary>
    /// Gives the SHA-1 digest of what was read so far. Reading it does not change it, so it can be read any number of times.
    /// </summary>
    byte[] GetSha1Digest();
}
