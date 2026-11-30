using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that transfer a photo to another folder, a timeline root or an album: the session key of its name, which the transferred
/// photo keeps, the session key of its passphrase, which the target wraps, and the passphrase that signs an anonymously created photo,
/// which a photo created with an author does not have. They are neither serialized nor cached.
/// </summary>
/// <param name="nameSessionKey">The session key of the name of the photo.</param>
/// <param name="passphraseSessionKey">The session key of the passphrase of the photo.</param>
/// <param name="passphraseForAnonymousMove">The passphrase of an anonymous photo, which it is signed with when it is transferred.</param>
internal readonly struct PhotoTransferSecrets(
    PgpSessionKey nameSessionKey,
    PgpSessionKey passphraseSessionKey,
    ReadOnlyMemory<byte>? passphraseForAnonymousMove)
{
    public PgpSessionKey NameSessionKey { get; } = nameSessionKey;

    public PgpSessionKey PassphraseSessionKey { get; } = passphraseSessionKey;

    public ReadOnlyMemory<byte>? PassphraseForAnonymousMove { get; } = passphraseForAnonymousMove;
}
