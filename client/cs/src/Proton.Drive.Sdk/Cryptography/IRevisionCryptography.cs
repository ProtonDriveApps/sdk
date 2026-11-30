using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Drive.Sdk.Nodes.Upload.Verification;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of revisions: the drafts and the content of uploads, and the content and the extended attributes of downloads.
/// </summary>
internal interface IRevisionCryptography
{
    /// <summary>
    /// Prepares the cryptographic part of creating a file draft in a parent folder: generates the keys of the file and its content key,
    /// encrypts its name and secrets, and signs them with the primary key of an address, which it keeps in the secrets of the draft.
    /// Nothing is created by this call: the file is created by the API request that carries the result.
    /// <see cref="INodeCryptography.GetNodeCreationSecretsOrThrow"/> checks that the parent can have a child.
    /// </summary>
    /// <param name="secrets">The secrets that create a child in the folder that contains the new file.</param>
    /// <param name="name">The name of the new file.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    FileCreationPayload PrepareFileCreation(NodeCreationSecrets secrets, ReadOnlyMemory<byte> name, AddressSigningKey signingKey);

    /// <summary>
    /// Prepares the cryptographic part of creating a revision draft of an existing file: keeps the keys of the file and the primary key of an
    /// address, which signs, in the secrets of the draft, which it returns. Nothing is created by this call.
    /// <see cref="GetRevisionCreationSecretsOrThrow"/> checks that the file can have a revision.
    /// </summary>
    /// <param name="secrets">The secrets that create a revision of the file.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    RevisionDraftSecrets PrepareRevisionCreation(RevisionCreationSecrets secrets, AddressSigningKey signingKey);

    /// <summary>
    /// Checks that a file can have a new revision, which a file whose key or content key could not be decrypted cannot, and gives the
    /// secrets that create it.
    /// </summary>
    /// <param name="secrets">The secrets of the file.</param>
    /// <param name="fileUid">The identifier of the file, which the message of the failure contains.</param>
    /// <returns>The secrets that create a revision of the file.</returns>
    /// <exception cref="InvalidOperationException">The file has no key, or no content key.</exception>
    RevisionCreationSecrets GetRevisionCreationSecretsOrThrow(FileSecrets secrets, NodeUid fileUid);

    /// <summary>
    /// Prepares the cryptographic part of uploading a content block: encrypts it and signs it with the keys of the draft. Nothing
    /// is uploaded by this call: the block is uploaded by the API request that carries the result. The caller verifies the encrypted
    /// block, see <see cref="VerifyBlock"/>, and encrypts it again when the verification fails.
    /// </summary>
    /// <param name="secrets">The secrets of the draft.</param>
    /// <param name="plainData">The plaintext of the block, which the call reads from where the stream is.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask<BlockUploadPayload> PrepareBlockUploadAsync(
        RevisionDraftSecrets secrets,
        BlockUploadPlainData plainData,
        CancellationToken cancellationToken);

    /// <summary>
    /// Prepares the cryptographic part of uploading a thumbnail: encrypts it and signs it with the keys of the draft. Nothing is uploaded
    /// by this call: the thumbnail is uploaded by the API request that carries the result.
    /// </summary>
    /// <param name="secrets">The secrets of the draft.</param>
    /// <param name="thumbnailContent">The thumbnail.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask<ThumbnailUploadPayload> PrepareThumbnailUploadAsync(
        RevisionDraftSecrets secrets,
        ReadOnlyMemory<byte> thumbnailContent,
        CancellationToken cancellationToken);

    /// <summary>
    /// Prepares the secrets that verify the blocks of a revision draft that was created through its own request, from the verification
    /// input that the API gives for it.
    /// </summary>
    /// <param name="secrets">The secrets of the draft.</param>
    /// <param name="verificationInput">The verification input of the revision.</param>
    /// <exception cref="NodeKeyAndSessionKeyMismatchException">The content key packet cannot be decrypted with the key of the file.</exception>
    BlockVerificationSecrets PrepareBlockVerification(RevisionDraftSecrets secrets, BlockVerificationInputResponse verificationInput);

    /// <summary>
    /// Prepares the secrets that verify the block of a small upload, from the content key packet that the upload sends.
    /// </summary>
    /// <param name="secrets">The secrets of the draft.</param>
    /// <param name="contentKeyPacket">The content key packet, which ends with the verification code.</param>
    /// <exception cref="NodeKeyAndSessionKeyMismatchException">The content key packet cannot be decrypted with the key of the file.</exception>
    BlockVerificationSecrets PrepareSmallUploadBlockVerification(RevisionDraftSecrets secrets, ReadOnlyMemory<byte> contentKeyPacket);

    /// <summary>
    /// Verifies an encrypted block by decrypting the beginning of it and comparing it with the beginning of the plaintext, which tells that
    /// the block was encrypted with the content key that the revision has, and gives the token that proves it to the API.
    /// </summary>
    /// <param name="secrets">The secrets that verify the blocks of the draft.</param>
    /// <param name="dataPacketPrefix">The beginning of the encrypted block, which is at least the first chunk of it.</param>
    /// <param name="plainDataPrefix">The beginning of the plaintext of the block.</param>
    /// <returns>The verification token of the block.</returns>
    /// <exception cref="SessionKeyAndDataPacketMismatchException">The block does not decrypt to the plaintext.</exception>
    VerificationToken VerifyBlock(BlockVerificationSecrets secrets, ReadOnlyMemory<byte> dataPacketPrefix, ReadOnlySpan<byte> plainDataPrefix);

    /// <summary>
    /// Prepares the cryptographic part of committing a revision: encrypts its extended attributes, signs the manifest of its blocks, both
    /// with the keys of the draft, and, for a photo, hashes the digest of the content with the hash key of the parent folder. The hash key
    /// is the one in the secrets of the draft of a new file, and the one of <paramref name="parentSecrets"/> for the draft of a new revision.
    /// Nothing is committed by this call: the revision is committed by the API request that carries the result.
    /// <see cref="INodeCryptography.GetNodeCreationSecretsOrThrow"/> checks that the parent can hold the hash.
    /// </summary>
    /// <param name="draftSecrets">The secrets of the draft.</param>
    /// <param name="parentSecrets">The secrets that create a child in the folder that contains the file, which the draft of a new revision of a photo needs.</param>
    /// <param name="isPhoto">Whether the content is a photo, which has the hash of its content.</param>
    /// <param name="blockDigests">The SHA-256 digests of the encrypted blocks, thumbnails first, in the order of the manifest.</param>
    /// <param name="extendedAttributes">The extended attributes, serialized.</param>
    /// <param name="contentSha1Digest">The SHA-1 digest of the content.</param>
    RevisionCommitPayload PrepareRevisionCommit(
        RevisionDraftSecrets draftSecrets,
        NodeCreationSecrets? parentSecrets,
        bool isPhoto,
        ReadOnlyMemory<ReadOnlyMemory<byte>> blockDigests,
        ReadOnlyMemory<byte> extendedAttributes,
        ReadOnlyMemory<byte> contentSha1Digest);

    /// <summary>
    /// Checks that the content of a file can be read, which a file whose key or content key could not be decrypted cannot, and gives the
    /// secrets that read it.
    /// </summary>
    /// <param name="secrets">The secrets of the file.</param>
    /// <param name="fileUid">The identifier of the file, which the message of the failure contains.</param>
    /// <returns>The secrets that read the content of the file.</returns>
    /// <exception cref="InvalidOperationException">The file has no key, or no content key.</exception>
    ContentReadingSecrets GetContentReadingSecretsOrThrow(FileSecrets secrets, NodeUid fileUid);

    /// <summary>
    /// Checks that a thumbnail of a file can be decrypted, which a file whose content key could not be decrypted cannot, and gives the
    /// secrets that decrypt it.
    /// </summary>
    /// <param name="secrets">The secrets of the file.</param>
    /// <param name="fileUid">The identifier of the file, which the message of the failure contains.</param>
    /// <returns>The secrets that decrypt a thumbnail of the file.</returns>
    /// <exception cref="InvalidOperationException">The file has no content key.</exception>
    ThumbnailDecryptionSecrets GetThumbnailDecryptionSecretsOrThrow(FileSecrets secrets, NodeUid fileUid);

    /// <summary>
    /// Creates a new hash of the plaintext content of a revision as it is read through it, which gives the SHA-1 digest of what was read so far.
    /// Each call gives a new hash. Whoever calls this disposes it.
    /// </summary>
    IRevisionPlaintextHash CreateRevisionPlaintextHash();

    /// <summary>
    /// Creates a new hash of the ciphertext of a content or thumbnail block, as stored, as it is read through it, which gives the SHA-256 digest
    /// of what was read so far. Whoever calls this disposes it.
    /// </summary>
    IBlockCiphertextHash CreateBlockCiphertextHash();

    /// <summary>
    /// Opens a stream that gives the plaintext of an encrypted block of the content of a file. It makes no request: the encrypted stream
    /// may be backed by an API response. <see cref="GetContentReadingSecretsOrThrow"/> checks that the content of the file can be read.
    /// </summary>
    /// <param name="secrets">The secrets that read the content of the file.</param>
    /// <param name="encryptedBlock">The encrypted block. The caller disposes it: disposing the returned stream leaves it open.</param>
    /// <returns>The stream of the plaintext, which the caller disposes.</returns>
    /// <exception cref="FileContentsDecryptionException">
    /// The block cannot be decrypted: when opening the stream, when reading it and when disposing it. Failures of the encrypted block
    /// propagate unchanged.
    /// </exception>
    Stream DecryptBlock(ContentReadingSecrets secrets, Stream encryptedBlock);

    /// <summary>
    /// Opens a stream that gives the plaintext of an encrypted thumbnail of a file, as <see cref="DecryptBlock"/> does for a block: it
    /// makes no request, and disposing the returned stream leaves the encrypted stream open.
    /// <see cref="GetThumbnailDecryptionSecretsOrThrow"/> checks that it can be decrypted.
    /// </summary>
    /// <param name="secrets">The secrets that decrypt a thumbnail of the file.</param>
    /// <param name="encryptedThumbnail">The encrypted thumbnail. The caller disposes it.</param>
    /// <returns>The stream of the plaintext, which the caller disposes.</returns>
    /// <exception cref="FileContentsDecryptionException">
    /// The thumbnail cannot be decrypted: when opening the stream, when reading it and when disposing it. Failures of the encrypted
    /// thumbnail propagate unchanged.
    /// </exception>
    Stream DecryptThumbnail(ThumbnailDecryptionSecrets secrets, Stream encryptedThumbnail);

    /// <summary>
    /// Decrypts the extended attributes of a revision of a file, which give the claimed size of its content: the decrypted bytes, none if
    /// the revision has none, or why they could not be decrypted. Their signature is not part of the result.
    /// <see cref="GetContentReadingSecretsOrThrow"/> checks that the file has the key that decrypts them.
    /// </summary>
    /// <param name="secrets">The secrets that read the content of the file.</param>
    /// <param name="extendedAttributes">The encrypted extended attributes of the revision, if it has some.</param>
    /// <param name="contentAuthorKeys">The keys of the claimed author of the content, that verify the extended attributes.</param>
    Result<ReadOnlyMemory<byte>?, DecryptionError> DecryptExtendedAttributes(
        ContentReadingSecrets secrets,
        PgpArmoredMessage? extendedAttributes,
        AuthorKeys contentAuthorKeys);

    /// <summary>
    /// Verifies the signature of the manifest of a downloaded revision: the digests of its thumbnails and its blocks, concatenated, against
    /// the signature that the API gives. An anonymous signer is verified with the key of the file. The result is null when the manifest
    /// verifies, and otherwise the reason that it does not: not signed, verification keys unavailable when the keys of the signer could
    /// not be fetched, no verification keys for a named signer without keys, or invalid signature. An error raised during the verification
    /// propagates.
    /// </summary>
    /// <param name="secrets">The secrets that read the content of the file, whose key verifies an anonymous signer.</param>
    /// <param name="digests">The SHA-256 digests of the encrypted thumbnails, by type, then of the encrypted blocks, in the order of the manifest.</param>
    /// <param name="manifestSignature">The signature of the manifest, which the revision does not have when it is not signed.</param>
    /// <param name="signerKeys">The keys of the signer of the manifest, which are none when the revision has no signature of its manifest.</param>
    SignatureVerificationFailureReason? VerifyRevisionManifest(
        ContentReadingSecrets secrets,
        ReadOnlyMemory<ReadOnlyMemory<byte>> digests,
        PgpArmoredSignature? manifestSignature,
        AuthorKeys? signerKeys);
}
