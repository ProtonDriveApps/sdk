namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// A hash of the ciphertext of a content or thumbnail block, as stored, which hashes it as it is read and gives the SHA-256 digest of what
/// was read so far. Whoever creates it disposes it.
/// </summary>
internal interface IBlockCiphertextHash : IDisposable
{
    /// <summary>
    /// Gives a stream that reads from the given one and adds everything read to the hash. Disposing the returned stream does not dispose the given one.
    /// </summary>
    Stream GetHashingReadStream(Stream stream);

    /// <summary>
    /// Gives the SHA-256 digest of what was read so far. Reading it does not change it, so it can be read any number of times.
    /// </summary>
    byte[] GetSha256Digest();
}
