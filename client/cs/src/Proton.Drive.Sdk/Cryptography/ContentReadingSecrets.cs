using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that read the content of a file: the key of the file, which decrypts its extended attributes and verifies a manifest signed
/// anonymously, and the session key of its content, which decrypts its blocks. They are neither serialized nor cached.
/// </summary>
/// <param name="fileKey">The key of the file node.</param>
/// <param name="contentKey">The session key of the content of the file.</param>
internal readonly struct ContentReadingSecrets(PgpPrivateKey fileKey, PgpSessionKey contentKey)
{
    public PgpPrivateKey FileKey { get; } = fileKey;

    public PgpSessionKey ContentKey { get; } = contentKey;
}
