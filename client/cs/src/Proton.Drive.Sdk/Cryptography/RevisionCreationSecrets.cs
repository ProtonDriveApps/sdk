using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that create a revision of an existing file: the key of the file, and the session key of its content. They are neither
/// serialized nor cached.
/// </summary>
/// <param name="fileKey">The key of the file node.</param>
/// <param name="contentKey">The session key of the content of the file.</param>
internal readonly struct RevisionCreationSecrets(PgpPrivateKey fileKey, PgpSessionKey contentKey)
{
    public PgpPrivateKey FileKey { get; } = fileKey;

    public PgpSessionKey ContentKey { get; } = contentKey;
}
