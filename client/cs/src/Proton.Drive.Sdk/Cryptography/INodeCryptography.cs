using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of nodes, which includes their moves.
/// </summary>
internal interface INodeCryptography
{
    /// <summary>
    /// Decrypts a folder, or an album, as the API returns it: its name, passphrase, key, hash key and extended attributes, verifying who wrote them and, when the
    /// folder is shared with the user, who invited the user to the share.
    /// </summary>
    /// <remarks>
    /// A part that cannot be decrypted is reported in the result, not thrown. The secrets of the result hold the parts that could be
    /// decrypted.
    /// </remarks>
    /// <param name="link">The link of the folder.</param>
    /// <param name="folderHashKey">The encrypted hash key of the folder.</param>
    /// <param name="extendedAttributes">The encrypted extended attributes of the folder, if it has any. They are verified against the keys
    /// of the author of the node, and read.</param>
    /// <param name="secrets">The secrets that decrypt the children of the share or the folder that contains the folder.</param>
    /// <param name="membership">The membership of the user in the folder, if the folder is shared with the user. The result holds the
    /// verification of the inviter exactly when it is passed.</param>
    /// <param name="verificationKeys">The keys that the decryption verifies with: the inviter's, which are present exactly when
    /// <paramref name="membership"/> is passed, and the keys of the author of the node and of the author of the name.</param>
    DecryptedFolder DecryptFolder(
        LinkDto link,
        PgpArmoredMessage folderHashKey,
        PgpArmoredMessage? extendedAttributes,
        NodeDecryptionSecrets secrets,
        ShareMembershipSummaryDto? membership,
        FolderVerificationKeys verificationKeys);

    /// <summary>
    /// Decrypts a file as the API returns it: its name, passphrase, key, content key and extended attributes, verifying who wrote them and,
    /// when the file is shared with the user, who invited the user to the share.
    /// </summary>
    /// <remarks>
    /// A part that cannot be decrypted is reported in the result, not thrown. The secrets of the result hold the parts that could be
    /// decrypted.
    /// </remarks>
    /// <param name="link">The link of the file.</param>
    /// <param name="file">The file properties of the link.</param>
    /// <param name="activeRevision">The active revision of the file.</param>
    /// <param name="secrets">The secrets that decrypt the children of the share or the folder that contains the file.</param>
    /// <param name="membership">The membership of the user in the file, if the file is shared with the user. The result holds the
    /// verification of the inviter exactly when it is passed.</param>
    /// <param name="verificationKeys">The keys that the decryption verifies with: the inviter's, which are present exactly when
    /// <paramref name="membership"/> is passed, and the keys of the author of the content, which verify the extended attributes, of the
    /// author of the node and of the author of the name.</param>
    DecryptedFile DecryptFile(
        LinkDto link,
        FileDto file,
        ActiveRevisionDto activeRevision,
        NodeDecryptionSecrets secrets,
        ShareMembershipSummaryDto? membership,
        FileVerificationKeys verificationKeys);

    /// <summary>
    /// Checks that a folder can decrypt the nodes it contains, which a folder whose key could not be decrypted cannot, and gives the
    /// secrets that decrypt them. A share always can, and its secrets convert to the same kind.
    /// </summary>
    /// <param name="secrets">The secrets of the folder.</param>
    /// <param name="folderUid">The identity of the folder, which the message of the failure names.</param>
    /// <param name="keyError">The error that tells why the folder has no key, if the caller has it: its message and those of its inner
    /// errors follow the name of the folder in the message of the failure.</param>
    /// <returns>The secrets that decrypt the children of the folder.</returns>
    /// <exception cref="InvalidOperationException">The folder has no key. The exception has no inner exception.</exception>
    NodeDecryptionSecrets GetNodeDecryptionSecretsOrThrow(FolderSecrets secrets, NodeUid folderUid, ProtonDriveError? keyError = null);

    /// <summary>
    /// Prepares the cryptographic part of creating a folder in a parent folder: generates its keys and encrypts its name, extended
    /// attributes and secrets, signed with the primary key of an address. Nothing is created by this call: the folder is created by the API
    /// request that carries the result. <see cref="GetNodeCreationSecretsOrThrow"/> checks that the parent can have a child.
    /// </summary>
    /// <param name="secrets">The secrets that create a child in the folder that contains the new folder.</param>
    /// <param name="name">The name of the new folder.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    /// <param name="extendedAttributes">The serialized extended attributes to encrypt, if the folder has any.</param>
    FolderCreationPayload PrepareFolderCreation(
        NodeCreationSecrets secrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey,
        ReadOnlyMemory<byte>? extendedAttributes);

    /// <summary>
    /// Prepares the cryptographic part of asking the API which of some candidate names are available in a folder: computes the keyed hash of
    /// each name with the hash key of the folder. Nothing is requested by this call.
    /// <see cref="GetAvailableNameLookupSecretsOrThrow"/> checks that the folder can.
    /// </summary>
    /// <param name="secrets">The secrets that look up names in the folder.</param>
    /// <param name="names">The candidate names, one batch of the lookup.</param>
    AvailableNameLookupPayload PrepareAvailableNameLookup(AvailableNameLookupSecrets secrets, IReadOnlyList<ReadOnlyMemory<byte>> names);

    /// <summary>
    /// Checks that a folder can have a child created in it, which a folder whose key or hash key could not be decrypted cannot, and gives
    /// the secrets that create it.
    /// </summary>
    /// <param name="secrets">The secrets of the folder.</param>
    /// <param name="parentUid">The identifier of the folder, which the message of the failure ends with.</param>
    /// <returns>The secrets that create a child in the folder.</returns>
    /// <exception cref="InvalidOperationException">The folder has no key, or no hash key.</exception>
    NodeCreationSecrets GetNodeCreationSecretsOrThrow(FolderSecrets secrets, NodeUid parentUid);

    /// <summary>
    /// Checks that a folder can hash the name of its children, which a folder whose hash key could not be decrypted cannot, and gives
    /// the secrets that look up names in it.
    /// </summary>
    /// <param name="secrets">The secrets of the folder.</param>
    /// <param name="parentUid">The identifier of the folder, which the message of the failure ends with.</param>
    /// <returns>The secrets that look up which names are available in the folder.</returns>
    /// <exception cref="InvalidOperationException">The folder has no hash key.</exception>
    AvailableNameLookupSecrets GetAvailableNameLookupSecretsOrThrow(FolderSecrets secrets, NodeUid parentUid);

    /// <summary>
    /// Checks that a node can be renamed, which a node whose name session key could not be decrypted cannot, and gives the secrets that
    /// rename it.
    /// </summary>
    /// <param name="secrets">The secrets of the node.</param>
    /// <param name="nodeUid">The identifier of the node, which the message of the failure ends with.</param>
    /// <returns>The secrets that rename the node.</returns>
    /// <exception cref="InvalidOperationException">The node has no name session key.</exception>
    RenameSecrets GetRenameSecretsOrThrow(NodeSecrets secrets, NodeUid nodeUid);

    /// <summary>
    /// Prepares the cryptographic part of moving a node to a folder, signed with the primary key of an address, which the call does not
    /// dispose of: encrypts its name for the target folder, keeping the name session key of the node, wraps its
    /// passphrase session key for the target folder, hashes the target name, and hashes the current name with the hash key of the current
    /// folder. Nothing is changed by this call: the node is moved by the API request that carries the result.
    /// <see cref="GetMoveSecretsOrThrow"/> checks that the node can be moved and <see cref="GetNodeCreationSecretsOrThrow"/> that both folders can.
    /// </summary>
    /// <param name="signingKey">The primary key of the address that signs, which is the membership address of the target folder.</param>
    /// <param name="nodeSecrets">The secrets that move the node.</param>
    /// <param name="targetParentSecrets">The secrets that create a child in the folder that the node moves to.</param>
    /// <param name="currentParentSecrets">The secrets that create a child in the folder that the node moves from.</param>
    /// <param name="currentName">The current name of the node.</param>
    /// <param name="newName">The name of the node in the target folder.</param>
    NodeMovePayload PrepareNodeMove(
        AddressSigningKey signingKey,
        MoveSecrets nodeSecrets,
        NodeCreationSecrets targetParentSecrets,
        NodeCreationSecrets currentParentSecrets,
        ReadOnlyMemory<byte> currentName,
        ReadOnlyMemory<byte> newName);

    /// <summary>
    /// Checks that a node can be moved, which a node whose name session key or passphrase session key could not be decrypted cannot, and
    /// gives the secrets that move it.
    /// </summary>
    /// <param name="secrets">The secrets of the node.</param>
    /// <param name="nodeUid">The identifier of the node, which the message of the failure ends with.</param>
    /// <returns>The secrets that move the node.</returns>
    /// <exception cref="InvalidOperationException">The node has no name session key, or no passphrase session key.</exception>
    MoveSecrets GetMoveSecretsOrThrow(NodeSecrets secrets, NodeUid nodeUid);
}
