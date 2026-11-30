using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that decrypt a thumbnail of a file: the session key of its content. They are neither serialized nor cached.
/// </summary>
/// <param name="contentKey">The session key of the content of the file.</param>
internal readonly struct ThumbnailDecryptionSecrets(PgpSessionKey contentKey)
{
    public PgpSessionKey ContentKey { get; } = contentKey;
}
