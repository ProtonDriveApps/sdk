using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that every node has, whatever its type. Each part can be missing, for example when it could not be decrypted.
/// </summary>
/// <param name="key">The unlocked key of the node.</param>
/// <param name="passphraseSessionKey">The session key of the passphrase of the node.</param>
/// <param name="nameSessionKey">The session key of the name of the node.</param>
/// <param name="passphraseForAnonymousMove">The passphrase of the node, which only a node that was signed anonymously has.</param>
internal readonly struct NodeSecrets(
    PgpPrivateKey? key,
    PgpSessionKey? passphraseSessionKey,
    PgpSessionKey? nameSessionKey,
    ReadOnlyMemory<byte>? passphraseForAnonymousMove)
{
    public PgpPrivateKey? Key { get; } = key;

    public PgpSessionKey? PassphraseSessionKey { get; } = passphraseSessionKey;

    public PgpSessionKey? NameSessionKey { get; } = nameSessionKey;

    public ReadOnlyMemory<byte>? PassphraseForAnonymousMove { get; } = passphraseForAnonymousMove;
}
