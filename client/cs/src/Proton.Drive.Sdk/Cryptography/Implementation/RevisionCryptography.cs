using System.Buffers;
using System.Security.Cryptography;
using CommunityToolkit.HighPerformance;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.IO;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Drive.Sdk.Nodes.Upload.Verification;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class RevisionCryptography : IRevisionCryptography
{
    private const int VerificationCodeLength = 32;

    public FileCreationPayload PrepareFileCreation(NodeCreationSecrets secrets, ReadOnlyMemory<byte> name, AddressSigningKey signingKey)
    {
        return NodeCreation.PrepareFile(secrets, name, signingKey);
    }

    public RevisionDraftSecrets PrepareRevisionCreation(RevisionCreationSecrets secrets, AddressSigningKey signingKey)
    {
        return new RevisionDraftSecrets(secrets.FileKey, secrets.ContentKey, signingKey.Key, secrets.ContentKey.IsAead(), parentHashKey: null);
    }

    public RevisionCreationSecrets GetRevisionCreationSecretsOrThrow(FileSecrets secrets, NodeUid fileUid)
    {
        if (secrets.Node.Key is not { } fileKey || secrets.ContentKey is not { } contentKey)
        {
            throw new InvalidOperationException($"Cannot create draft for file {fileUid} with missing secrets");
        }

        return new RevisionCreationSecrets(fileKey, contentKey);
    }

    public ContentReadingSecrets GetContentReadingSecretsOrThrow(FileSecrets secrets, NodeUid fileUid)
    {
        var fileKey = secrets.Node.Key ?? throw new InvalidOperationException($"Node key not available for file {fileUid}");
        var contentKey = secrets.ContentKey ?? throw new InvalidOperationException($"Content key not available for file {fileUid}");

        return new ContentReadingSecrets(fileKey, contentKey);
    }

    public bool TryGetThumbnailDecryptionSecrets(FileSecrets secrets, out ThumbnailDecryptionSecrets thumbnailSecrets)
    {
        if (secrets.ContentKey is not { } contentKey)
        {
            thumbnailSecrets = default;
            return false;
        }

        thumbnailSecrets = new ThumbnailDecryptionSecrets(contentKey);
        return true;
    }

    public IRevisionPlaintextHash CreateRevisionPlaintextHash()
    {
        return new Sha1RevisionPlaintextHash();
    }

    public IBlockCiphertextHash CreateBlockCiphertextHash()
    {
        return new Sha256BlockCiphertextHash();
    }

    public Stream DecryptBlock(ContentReadingSecrets secrets, Stream encryptedBlock)
    {
        return DecryptionFailureMappingStream.Open(secrets.ContentKey, encryptedBlock);
    }

    public Stream DecryptThumbnail(ThumbnailDecryptionSecrets secrets, Stream encryptedThumbnail)
    {
        return DecryptionFailureMappingStream.Open(secrets.ContentKey, encryptedThumbnail);
    }

    public Result<ReadOnlyMemory<byte>?, NodeMetadataDecryptionException> DecryptExtendedAttributes(
        ContentReadingSecrets secrets,
        PgpArmoredMessage? extendedAttributes,
        AuthorKeys contentAuthorKeys)
    {
        return ExtendedAttributesDecryption.Decrypt(extendedAttributes, secrets.FileKey, contentAuthorKeys).ExtendedAttributes;
    }

    public async ValueTask<BlockUploadPayload> PrepareBlockUploadAsync(
        RevisionDraftSecrets secrets,
        BlockUploadPlainData plainData,
        CancellationToken cancellationToken)
    {
        var encryption = await EncryptContentBlockAsync(secrets, plainData.Stream, cancellationToken).ConfigureAwait(false);

        return new BlockUploadPayload
        {
            EncryptedContentStream = encryption.EncryptedContentStream,
            Sha256Digest = encryption.Sha256Digest,
            EncryptedSignature = encryption.EncryptedSignature,
        };
    }

    public async ValueTask<ThumbnailUploadPayload> PrepareThumbnailUploadAsync(
        RevisionDraftSecrets secrets,
        ReadOnlyMemory<byte> thumbnailContent,
        CancellationToken cancellationToken)
    {
        var encryptedThumbnailStream = ProtonDriveClient.MemoryStreamManager.GetStream();

        try
        {
            var encryptingStream = secrets.ContentKey.OpenEncryptingAndSigningReadStream(
                thumbnailContent.AsStream(),
                secrets.SigningKey,
                PgpEncoding.None,
                PgpCompression.None,
                GetProfile(secrets),
                DriveCryptography.AeadStreamingChunkLength);

            await using (encryptingStream.ConfigureAwait(false))
            {
                using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var hashingStream = new HashingReadStream(encryptingStream, sha256, leaveOpen: true);

                await using (hashingStream.ConfigureAwait(false))
                {
                    await hashingStream.CopyToAsync(encryptedThumbnailStream, cancellationToken).ConfigureAwait(false);
                }

                return new ThumbnailUploadPayload
                {
                    EncryptedThumbnailStream = encryptedThumbnailStream,
                    Sha256Digest = sha256.GetCurrentHash(),
                };
            }
        }
        catch
        {
            await encryptedThumbnailStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public RevisionCommitPayload PrepareRevisionCommit(
        RevisionDraftSecrets draftSecrets,
        NodeCreationSecrets? parentSecrets,
        bool isPhoto,
        ReadOnlyMemory<ReadOnlyMemory<byte>> blockDigests,
        ReadOnlyMemory<byte> extendedAttributes,
        ReadOnlyMemory<byte> contentSha1Digest)
    {
        var encryptedExtendedAttributes = draftSecrets.FileKey.EncryptAndSign(
            extendedAttributes.Span,
            draftSecrets.SigningKey,
            PgpEncoding.None,
            PgpCompression.Default,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        PgpArmoredSignature manifestSignature;

        var manifest = BuildRentedManifest(blockDigests.Span, out var manifestLength);

        try
        {
            manifestSignature = PgpArmoredSignature.Encode(draftSecrets.SigningKey.Sign(manifest.AsSpan(0, manifestLength)));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifest);
        }

        ReadOnlyMemory<byte>? photoContentHash = null;

        if (isPhoto)
        {
            // Callers check that the parent can hold the hash, for the draft of a new revision, before they ask for the commit.
            var parentHashKey = parentSecrets?.HashKey ?? draftSecrets.ParentHashKey
                ?? throw new InvalidOperationException("The parent folder does not have a hash key");

            photoContentHash = ContentHashing.HashContentDigest(contentSha1Digest, parentHashKey.Span);
        }

        return new RevisionCommitPayload
        {
            ExtendedAttributes = PgpArmoredMessage.Encode(encryptedExtendedAttributes),
            ManifestSignature = manifestSignature,
            PhotoContentHash = photoContentHash,
        };
    }

    public SignatureVerificationFailureReason? VerifyRevisionManifest(
        ContentReadingSecrets secrets,
        ReadOnlyMemory<ReadOnlyMemory<byte>> digests,
        PgpArmoredSignature? manifestSignature,
        AuthorKeys? signerKeys)
    {
        if (manifestSignature is not { } signature)
        {
            return SignatureVerificationFailureReason.NotSigned;
        }

        // The armor of a signature that is there is decoded before the keys of the signer are looked at, and outside the mapping of the
        // reasons: a signature that cannot be decoded propagates its error, whoever the signer is.
        var decodedSignature = signature.Decode();

        var keys = signerKeys
            ?? throw new ArgumentException("The keys of the signer are needed to verify a signed manifest", nameof(signerKeys));

        if (keys.FetchException is not null)
        {
            return SignatureVerificationFailureReason.VerificationKeysUnavailable;
        }

        // An anonymous signer signed with the key of the file.
        var verificationKeys = keys.Author == Author.Anonymous ? GetFileVerificationKeys(secrets) : keys.Keys;

        if (verificationKeys.Count == 0)
        {
            return SignatureVerificationFailureReason.NoVerificationKeys;
        }

        var manifest = BuildRentedManifest(digests.Span, out var manifestLength);

        try
        {
            var verificationResult = new PgpKeyRing(verificationKeys).Verify(manifest.AsSpan(0, manifestLength), decodedSignature.Span);

            return ToFailureReason(verificationResult.Status);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifest);
        }
    }

    public BlockVerificationSecrets PrepareBlockVerification(RevisionDraftSecrets secrets, BlockVerificationInputResponse verificationInput)
    {
        return new BlockVerificationSecrets(DecryptSessionKey(secrets.FileKey, verificationInput.ContentKeyPacket), verificationInput.VerificationCode);
    }

    public BlockVerificationSecrets PrepareSmallUploadBlockVerification(RevisionDraftSecrets secrets, ReadOnlyMemory<byte> contentKeyPacket)
    {
        return new BlockVerificationSecrets(DecryptSessionKey(secrets.FileKey, contentKeyPacket), contentKeyPacket[^VerificationCodeLength..]);
    }

    public VerificationToken VerifyBlock(BlockVerificationSecrets secrets, ReadOnlyMemory<byte> dataPacketPrefix, ReadOnlySpan<byte> plainDataPrefix)
    {
        try
        {
            var verificationLength = Math.Min(DriveCryptography.MaxPlainDataVerificationLength, plainDataPrefix.Length);
            using var decryptingStream = secrets.SessionKey.OpenDecryptingStream(dataPacketPrefix.AsStream());

            Span<byte> decryptedDataPrefix = stackalloc byte[verificationLength];

            var numberOfBytesRead = decryptingStream.ReadAtLeast(
                decryptedDataPrefix,
                decryptedDataPrefix.Length,
                throwOnEndOfStream: false);

            if (numberOfBytesRead != verificationLength
                || !plainDataPrefix[..verificationLength].SequenceEqual(decryptedDataPrefix))
            {
                throw new SessionKeyAndDataPacketMismatchException("Mismatched plaintext verification");
            }
        }
        catch (Exception e) when (e is not SessionKeyAndDataPacketMismatchException)
        {
            throw new SessionKeyAndDataPacketMismatchException(e);
        }

        return VerificationToken.Create(secrets.VerificationCode.Span, dataPacketPrefix.Span);
    }

    private static IReadOnlyList<PgpPublicKey> GetFileVerificationKeys(ContentReadingSecrets secrets)
    {
        return [secrets.FileKey.ToPublic()];
    }

    private static byte[] BuildRentedManifest(ReadOnlySpan<ReadOnlyMemory<byte>> digests, out int manifestLength)
    {
        manifestLength = 0;

        foreach (var digest in digests)
        {
            manifestLength += digest.Length;
        }

        var manifest = ArrayPool<byte>.Shared.Rent(manifestLength);

        var manifestOffset = 0;

        foreach (var digest in digests)
        {
            digest.Span.CopyTo(manifest.AsSpan(manifestOffset));
            manifestOffset += digest.Length;
        }

        return manifest;
    }

    private static SignatureVerificationFailureReason? ToFailureReason(PgpVerificationStatus status)
    {
        return status switch
        {
            PgpVerificationStatus.Ok => null,

            // The reasons of the manifest are limited to not signed, verification keys unavailable, no verification keys and invalid signature.
            // A signature that is there and that the library reports as not signed stays NotSigned, unlike the separately given signatures,
            // which give VerificationError.
            PgpVerificationStatus.NotSigned => SignatureVerificationFailureReason.NotSigned,
            _ => SignatureVerificationFailureReason.InvalidSignature,
        };
    }

    private static PgpSessionKey DecryptSessionKey(PgpPrivateKey nodeKey, ReadOnlyMemory<byte> contentKeyPacket)
    {
        try
        {
            return nodeKey.DecryptSessionKey(contentKeyPacket.Span);
        }
        catch (Exception e)
        {
            throw new NodeKeyAndSessionKeyMismatchException(e);
        }
    }

    private static PgpProfile GetProfile(RevisionDraftSecrets secrets)
    {
        return secrets.ContentIsAead ? PgpProfile.ProtonAead : PgpProfile.Proton;
    }

    private static async ValueTask<EncryptedContentBlock> EncryptContentBlockAsync(
        RevisionDraftSecrets secrets,
        Stream plaintextContent,
        CancellationToken cancellationToken)
    {
        var encryptedContentStream = TransferBufferStreamProvider.GetBufferStream();

        try
        {
            var signatureStream = ProtonDriveClient.MemoryStreamManager.GetStream();

            await using (signatureStream.ConfigureAwait(false))
            {
                var encryptingStream = secrets.ContentKey.OpenEncryptingAndSigningReadStream(
                    plaintextContent,
                    signatureStream,
                    secrets.SigningKey,
                    PgpEncoding.None,
                    PgpCompression.None,
                    EncryptionState.Plain,
                    GetProfile(secrets),
                    DriveCryptography.AeadStreamingChunkLength);

                await using (encryptingStream.ConfigureAwait(false))
                {
                    using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var encryptingHashingStream = new HashingReadStream(encryptingStream, sha256, leaveOpen: true);

                    await using (encryptingHashingStream.ConfigureAwait(false))
                    {
                        await encryptingHashingStream.CopyToAsync(encryptedContentStream, cancellationToken).ConfigureAwait(false);
                    }

                    var encryptedSignature = PgpEncrypter.Encrypt(
                        signatureStream.GetBuffer().AsSpan()[..(int)signatureStream.Length],
                        secrets.FileKey,
                        PgpEncoding.None,
                        PgpCompression.None,
                        PgpProfile.Proton,
                        DriveCryptography.AeadStreamingChunkLength);

                    return new EncryptedContentBlock(encryptedContentStream, sha256.GetCurrentHash(), PgpArmoredMessage.Encode(encryptedSignature));
                }
            }
        }
        catch
        {
            await encryptedContentStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private readonly record struct EncryptedContentBlock(Stream EncryptedContentStream, byte[] Sha256Digest, PgpArmoredMessage EncryptedSignature);
}
