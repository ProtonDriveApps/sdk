using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of photos: albums, photo transfers and the search for duplicates.
/// </summary>
internal interface IPhotoCryptography
{
    /// <summary>
    /// Prepares the cryptographic part of creating an album in a parent folder: generates its keys and encrypts its name and secrets, signed
    /// with the primary key of an address. Nothing is created by this call: the album is created by the API request that carries the
    /// result. <see cref="INodeCryptography.GetNodeCreationSecretsOrThrow"/> checks that the parent can have a child.
    /// </summary>
    /// <param name="secrets">The secrets that create a child in the folder that contains the new album.</param>
    /// <param name="name">The name of the new album.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    /// <param name="extendedAttributes">The serialized extended attributes to encrypt, if the album has any.</param>
    FolderCreationPayload PrepareAlbumCreation(
        NodeCreationSecrets secrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey,
        ReadOnlyMemory<byte>? extendedAttributes);

    /// <summary>
    /// Prepares the cryptographic part of renaming an album: encrypts the new name for the parent folder, keeping the name session key of
    /// the album, signed with the primary key of an address, and hashes it. Nothing is changed by this call: the album is renamed by the API
    /// request that carries the result. <see cref="INodeCryptography.GetRenameSecretsOrThrow"/> checks that the album can be renamed and
    /// <see cref="INodeCryptography.GetNodeCreationSecretsOrThrow"/> that the parent can hold the name.
    /// </summary>
    /// <param name="parentSecrets">The secrets that create a child in the folder that contains the album.</param>
    /// <param name="albumSecrets">The secrets that rename the album.</param>
    /// <param name="name">The new name.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    AlbumRenamePayload PrepareAlbumRename(
        NodeCreationSecrets parentSecrets,
        RenameSecrets albumSecrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey);

    /// <summary>
    /// Prepares the cryptographic part of transferring a photo to a folder, a timeline root or an album, with the primary key of an address,
    /// which the call does not dispose of: encrypts its name for the target, keeping the name session key of
    /// the photo, wraps its passphrase session key for the target, and hashes the name and the content with the hash key of the target.
    /// Nothing is changed by this call: the photo is transferred by the API request that carries the result.
    /// <see cref="INodeCryptography.GetNodeCreationSecretsOrThrow"/> checks that the target can have a child and <see cref="GetPhotoTransferSecretsOrThrow"/> that the photo
    /// can be transferred.
    /// </summary>
    /// <param name="signingKey">The primary key of the address that signs, which is the membership address of the target.</param>
    /// <param name="targetSecrets">The secrets that create a child in the folder that the photo is transferred to.</param>
    /// <param name="photoSecrets">The secrets that transfer the photo.</param>
    /// <param name="name">The name of the photo.</param>
    /// <param name="contentSha1Digest">The SHA-1 digest of the content of the photo.</param>
    PhotoTransferPayload PreparePhotoTransfer(
        AddressSigningKey signingKey,
        NodeCreationSecrets targetSecrets,
        PhotoTransferSecrets photoSecrets,
        ReadOnlyMemory<byte> name,
        ReadOnlyMemory<byte> contentSha1Digest);

    /// <summary>
    /// Checks that a photo can be transferred, which a photo whose name session key or passphrase session key could not be decrypted
    /// cannot, and gives the secrets that transfer it.
    /// </summary>
    /// <param name="secrets">The secrets of the photo.</param>
    /// <param name="photoUid">The identifier of the photo, which the message of the failure ends with.</param>
    /// <returns>The secrets that transfer the photo.</returns>
    /// <exception cref="InvalidOperationException">The photo has no name session key, or no passphrase session key.</exception>
    PhotoTransferSecrets GetPhotoTransferSecretsOrThrow(FileSecrets secrets, NodeUid photoUid);

    /// <summary>
    /// Prepares the cryptographic part of searching for the duplicates of a photo in the photos root folder: hashes its name with the hash
    /// key of the folder. Nothing is requested by this call. <see cref="GetPhotoContentHashingSecretsOrThrow"/> checks that the folder can.
    /// </summary>
    /// <param name="secrets">The secrets that hash in the photos root folder.</param>
    /// <param name="name">The name of the photo.</param>
    DuplicateSearchPayload PrepareDuplicateSearch(PhotoContentHashingSecrets secrets, ReadOnlyMemory<byte> name);

    /// <summary>
    /// Hashes the content of a photo with the hash key of the photos root folder, once a name matched in the search that
    /// <see cref="PrepareDuplicateSearch"/> prepared. <see cref="GetPhotoContentHashingSecretsOrThrow"/> checks that the folder can.
    /// </summary>
    /// <param name="secrets">The secrets that hash in the photos root folder.</param>
    /// <param name="contentSha1Digest">The SHA-1 digest of the content of the photo.</param>
    ReadOnlyMemory<byte> HashPhotoContent(PhotoContentHashingSecrets secrets, ReadOnlyMemory<byte> contentSha1Digest);

    /// <summary>
    /// Checks that the photos root folder can hash the name and the content of a photo, which a folder whose hash key could not be
    /// decrypted cannot, and gives the secrets that hash them.
    /// </summary>
    /// <param name="secrets">The secrets of the photos root folder.</param>
    /// <returns>The secrets that hash the name and the content of a photo in the photos root folder.</returns>
    /// <exception cref="InvalidOperationException">The folder has no hash key.</exception>
    PhotoContentHashingSecrets GetPhotoContentHashingSecretsOrThrow(FolderSecrets secrets);
}
