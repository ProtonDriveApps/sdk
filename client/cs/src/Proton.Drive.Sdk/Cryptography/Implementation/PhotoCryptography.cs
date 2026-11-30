using Proton.Drive.Sdk.Nodes;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class PhotoCryptography : IPhotoCryptography
{
    public FolderCreationPayload PrepareAlbumCreation(
        NodeCreationSecrets secrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey,
        ReadOnlyMemory<byte>? extendedAttributes)
    {
        return NodeCreation.PrepareFolder(secrets, name, signingKey, extendedAttributes);
    }

    public AlbumRenamePayload PrepareAlbumRename(
        NodeCreationSecrets parentSecrets,
        RenameSecrets albumSecrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey)
    {
        NameEncryption.EncryptAndHash(
            name.Span,
            parentSecrets.FolderKey,
            parentSecrets.HashKey.Span,
            albumSecrets.NameSessionKey,
            signingKey.Key,
            out var encryptedName,
            out var nameHashDigest);

        return new AlbumRenamePayload { Name = PgpArmoredMessage.Encode(encryptedName), NameHashDigest = nameHashDigest };
    }

    public PhotoTransferPayload PreparePhotoTransfer(
        AddressSigningKey signingKey,
        NodeCreationSecrets targetSecrets,
        PhotoTransferSecrets photoSecrets,
        ReadOnlyMemory<byte> name,
        ReadOnlyMemory<byte> contentSha1Digest)
    {
        // Never disposed: the account client owns the key and may return the same key object to the next item.
        var signingPrivateKey = signingKey.Key;

        // Encrypts the name and wraps the passphrase session key for the target, like a node move, and hashes the name and the
        // content with the hash key of the target. Mirrors the JS AlbumsCryptoService.encryptPhotoForAlbum.
        var reparenting = NodeReparenting.Prepare(
            photoSecrets.NameSessionKey,
            photoSecrets.PassphraseSessionKey,
            photoSecrets.PassphraseForAnonymousMove,
            name.Span,
            targetSecrets.FolderKey,
            signingPrivateKey);

        var nameHashDigest = NameEncryption.HashName(name.Span, targetSecrets.HashKey.Span);
        var contentHash = ContentHashing.HashContentDigest(contentSha1Digest, targetSecrets.HashKey.Span);

        return new PhotoTransferPayload
        {
            Name = reparenting.Name,
            NameHashDigest = nameHashDigest,
            ContentHash = contentHash,
            Passphrase = reparenting.Passphrase,
            PassphraseSignature = reparenting.PassphraseSignature,
        };
    }

    public PhotoTransferSecrets GetPhotoTransferSecretsOrThrow(FileSecrets secrets, NodeUid photoUid)
    {
        var keys = NodeReparenting.GetReparentingKeysOrThrow(secrets.Node, photoUid);

        return new PhotoTransferSecrets(keys.NameSessionKey, keys.PassphraseSessionKey, keys.PassphraseForAnonymousMove);
    }

    public DuplicateSearchPayload PrepareDuplicateSearch(PhotoContentHashingSecrets secrets, ReadOnlyMemory<byte> name)
    {
        return new DuplicateSearchPayload { NameHashDigest = NameEncryption.HashName(name.Span, secrets.HashKey.Span) };
    }

    public ReadOnlyMemory<byte> HashPhotoContent(PhotoContentHashingSecrets secrets, ReadOnlyMemory<byte> contentSha1Digest)
    {
        return ContentHashing.HashContentDigest(contentSha1Digest, secrets.HashKey.Span);
    }

    public PhotoContentHashingSecrets GetPhotoContentHashingSecretsOrThrow(FolderSecrets secrets)
    {
        var hashKey = secrets.HashKey ?? throw new InvalidOperationException("Photos root hash key not available");

        return new PhotoContentHashingSecrets(hashKey);
    }
}
