using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that move a node to another folder: the session key of its name, which the moved node keeps, the session key of its
/// passphrase, which the target folder wraps, and the passphrase that signs an anonymously created node, which a node created with an
/// author does not have. They are neither serialized nor cached.
/// </summary>
/// <param name="nameSessionKey">The session key of the name of the node.</param>
/// <param name="passphraseSessionKey">The session key of the passphrase of the node.</param>
/// <param name="passphraseForAnonymousMove">The passphrase of an anonymous node, which it is signed with when it moves.</param>
internal readonly struct MoveSecrets(PgpSessionKey nameSessionKey, PgpSessionKey passphraseSessionKey, ReadOnlyMemory<byte>? passphraseForAnonymousMove)
{
    public PgpSessionKey NameSessionKey { get; } = nameSessionKey;

    public PgpSessionKey PassphraseSessionKey { get; } = passphraseSessionKey;

    public ReadOnlyMemory<byte>? PassphraseForAnonymousMove { get; } = passphraseForAnonymousMove;
}
