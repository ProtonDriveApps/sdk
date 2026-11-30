using Proton.Cryptography.Pgp;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Prepares the creation of a node in a parent folder: its keys, its encrypted name and passphrase, signed with the primary key of an
/// address, and the lookup hash of its name. A folder, or an album, also has its hash key and, when it has some, its extended attributes;
/// a file has its content key. The hash key and the content key are signed with the key of the new node.
/// </summary>
internal static class NodeCreation
{
    /// <summary>
    /// Prepares a folder, or an album, in a parent folder.
    /// </summary>
    public static FolderCreationPayload PrepareFolder(
        NodeCreationSecrets parentSecrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey,
        ReadOnlyMemory<byte>? extendedAttributes)
    {
        var hashKey = KeyGeneration.GenerateFolderHashKey();

        var node = PrepareNode(
            name,
            parentSecrets.FolderKey,
            parentSecrets.HashKey.Span,
            signingKey.Key,
            PgpProfile.Proton,
            out var key,
            out var nameSessionKey,
            out var passphraseSessionKey);

        var nodeSecrets = new NodeSecrets(key, passphraseSessionKey, nameSessionKey, passphraseForAnonymousMove: null);

        return new FolderCreationPayload
        {
            Node = node,
            HashKey = PgpArmoredMessage.Encode(EncryptHashKey(hashKey, key)),
            ExtendedAttributes = EncryptExtendedAttributes(extendedAttributes, key, signingKey.Key),
            Secrets = new FolderSecrets(nodeSecrets, hashKey),
        };
    }

    /// <summary>
    /// Prepares a file in a parent folder.
    /// </summary>
    public static FileCreationPayload PrepareFile(NodeCreationSecrets parentSecrets, ReadOnlyMemory<byte> name, AddressSigningKey signingKey)
    {
        var signingPrivateKey = signingKey.Key;

        var node = PrepareNode(
            name,
            parentSecrets.FolderKey,
            parentSecrets.HashKey.Span,
            signingPrivateKey,
            PgpProfile.ProtonAead,
            out var nodeKey,
            out var nameSessionKey,
            out var passphraseSessionKey);

        var contentKey = PgpSessionKey.GenerateForAead();
        var contentKeyPacket = nodeKey.EncryptSessionKey(contentKey);

        var fileSecrets = new FileSecrets(new NodeSecrets(nodeKey, passphraseSessionKey, nameSessionKey, passphraseForAnonymousMove: null), contentKey);

        return new FileCreationPayload
        {
            Node = node,
            ContentKeyPacket = contentKeyPacket,
            ContentKeySignature = PgpArmoredSignature.Encode(nodeKey.Sign(contentKey.Export())),
            FileSecrets = fileSecrets,
            DraftSecrets = new RevisionDraftSecrets(nodeKey, contentKey, signingPrivateKey, contentKey.IsAead(), parentSecrets.HashKey),
        };
    }

    /// <summary>
    /// Encrypts the extended attributes of a folder-like node with the key of the node, and signs them, if there are any.
    /// </summary>
    private static PgpArmoredMessage? EncryptExtendedAttributes(ReadOnlyMemory<byte>? extendedAttributes, PgpPrivateKey nodeKey, PgpPrivateKey signingKey)
    {
        if (extendedAttributes is not { } attributes)
        {
            return null;
        }

        var encrypted = nodeKey.EncryptAndSign(
            attributes.Span,
            signingKey,
            PgpEncoding.None,
            PgpCompression.Default,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        return PgpArmoredMessage.Encode(encrypted);
    }

    /// <summary>
    /// Encrypts the hash key of a folder with the key of the folder, and signs it with the same key.
    /// </summary>
    private static ArraySegment<byte> EncryptHashKey(byte[] hashKey, PgpPrivateKey nodeKey)
    {
        return nodeKey.EncryptAndSign(
            hashKey,
            nodeKey,
            PgpEncoding.None,
            PgpCompression.None,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);
    }

    /// <summary>
    /// Prepares what every node has: its key, its passphrase and its name, encrypted for its parent folder and signed.
    /// </summary>
    private static NodeCreationPayload PrepareNode(
        ReadOnlyMemory<byte> name,
        PgpPrivateKey parentFolderKey,
        ReadOnlySpan<byte> parentFolderHashKey,
        PgpPrivateKey signingKey,
        PgpProfile pgpProfile,
        out PgpPrivateKey key,
        out PgpSessionKey nameSessionKey,
        out PgpSessionKey passphraseSessionKey)
    {
        key = PgpPrivateKey.Generate("Drive key", "no-reply@proton.me", KeyGenerationAlgorithm.Default, pgpProfile);
        nameSessionKey = PgpSessionKey.Generate();

        Span<byte> passphraseBuffer = stackalloc byte[KeyGeneration.PassphraseBufferRequiredLength];
        var passphrase = KeyGeneration.GeneratePassphrase(passphraseBuffer);

        passphraseSessionKey = PgpSessionKey.Generate();
        var passphraseEncryptionSecrets = new EncryptionSecrets(parentFolderKey, passphraseSessionKey);

        var encryptedKeyPassphrase = PgpEncrypter.EncryptAndSign(
            passphrase,
            passphraseEncryptionSecrets,
            signingKey,
            out var passphraseSignature,
            PgpEncoding.None,
            PgpCompression.None,
            EncryptionState.Plain,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        var lockedKey = key.Lock(passphrase);

        NameEncryption.EncryptAndHash(
            name.Span,
            parentFolderKey,
            parentFolderHashKey,
            nameSessionKey,
            signingKey,
            out var encryptedName,
            out var nameHashDigest);

        return new NodeCreationPayload
        {
            Name = PgpArmoredMessage.Encode(encryptedName),
            NameHashDigest = nameHashDigest,
            Key = PgpArmoredSecretKey.Encode(lockedKey),
            Passphrase = PgpArmoredMessage.Encode(encryptedKeyPassphrase),
            PassphraseSignature = PgpArmoredSignature.Encode(passphraseSignature),
        };
    }
}
