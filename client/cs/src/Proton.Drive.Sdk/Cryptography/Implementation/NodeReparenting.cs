using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// What a node needs to be placed under another parent, which a move and the transfer of a photo both do.
/// </summary>
internal static class NodeReparenting
{
    public static ReparentingKeys GetReparentingKeysOrThrow(NodeSecrets secrets, NodeUid nodeUid)
    {
        var nameSessionKey = secrets.NameSessionKey ?? throw new InvalidOperationException($"Name session key not available for {nodeUid}");
        var passphraseSessionKey = secrets.PassphraseSessionKey
            ?? throw new InvalidOperationException($"Passphrase session key not available for {nodeUid}");

        return new ReparentingKeys(nameSessionKey, passphraseSessionKey, secrets.PassphraseForAnonymousMove);
    }

    /// <summary>
    /// Encrypts the name and wraps the passphrase session key for the target parent, and signs the passphrase of a node signed anonymously.
    /// </summary>
    public static NodeReparentingOutput Prepare(
        PgpSessionKey nameSessionKey,
        PgpSessionKey passphraseSessionKey,
        ReadOnlyMemory<byte>? passphraseForAnonymousMove,
        ReadOnlySpan<byte> name,
        PgpPrivateKey targetParentKey,
        PgpPrivateKey signingKey)
    {
        var encryptedName = NameEncryption.Encrypt(name, targetParentKey, nameSessionKey, signingKey);
        var passphraseKeyPacket = targetParentKey.EncryptSessionKey(passphraseSessionKey);

        PgpArmoredSignature? passphraseSignature = null;

        if (passphraseForAnonymousMove is { } anonymousPassphrase)
        {
            passphraseSignature = PgpArmoredSignature.Encode(signingKey.Sign(anonymousPassphrase.Span));
        }

        return new NodeReparentingOutput
        {
            Name = PgpArmoredMessage.Encode(encryptedName),
            Passphrase = PgpArmoredMessage.Encode(passphraseKeyPacket),
            PassphraseSignature = passphraseSignature,
        };
    }

    public readonly record struct ReparentingKeys(
        PgpSessionKey NameSessionKey,
        PgpSessionKey PassphraseSessionKey,
        ReadOnlyMemory<byte>? PassphraseForAnonymousMove);
}
