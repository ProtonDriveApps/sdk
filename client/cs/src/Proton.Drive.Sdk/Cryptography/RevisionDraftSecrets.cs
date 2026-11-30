using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that an upload keeps for the life of a revision draft. They are neither serialized nor cached, and the keys they hold are not
/// disposed by whoever holds them.
/// </summary>
/// <param name="fileKey">The unlocked key of the file.</param>
/// <param name="contentKey">The session key of the content of the file.</param>
/// <param name="signingKey">The primary key of the address that signs the upload.</param>
/// <param name="contentIsAead">Whether the content key encrypts with AEAD.</param>
/// <param name="parentHashKey">The hash key of the parent folder, which only the draft of a new file has.</param>
internal readonly struct RevisionDraftSecrets(
    PgpPrivateKey fileKey,
    PgpSessionKey contentKey,
    PgpPrivateKey signingKey,
    bool contentIsAead,
    ReadOnlyMemory<byte>? parentHashKey)
{
    public PgpPrivateKey FileKey { get; } = fileKey;

    public PgpSessionKey ContentKey { get; } = contentKey;

    public PgpPrivateKey SigningKey { get; } = signingKey;

    public bool ContentIsAead { get; } = contentIsAead;

    public ReadOnlyMemory<byte>? ParentHashKey { get; } = parentHashKey;
}
