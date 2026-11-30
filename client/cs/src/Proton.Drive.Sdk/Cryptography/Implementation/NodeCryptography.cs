using System.Text;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class NodeCryptography : INodeCryptography
{
    private const string SharingInviterSigningContext = "drive.share-member.inviter";

    public DecryptedFolder DecryptFolder(
        LinkDto link,
        PgpArmoredMessage folderHashKey,
        PgpArmoredMessage? extendedAttributes,
        NodeDecryptionSecrets secrets,
        ShareMembershipSummaryDto? membership,
        FolderVerificationKeys verificationKeys)
    {
        var invitationAuthor = VerifyInviter(membership, verificationKeys.Inviter, secrets.ParentKey);

        var decryptedLink = LinkDecryption.Decrypt(link, secrets.ParentKey, verificationKeys.NodeAuthor, verificationKeys.NameAuthor);

        var hashKey = DecryptHashKey(folderHashKey, decryptedLink.NodeKey, decryptedLink.NodeAuthorKeys);

        var decryptedExtendedAttributes = ExtendedAttributesDecryption.Decrypt(extendedAttributes, decryptedLink.NodeKey, verificationKeys.NodeAuthor);

        // The hash key reaches the key author with its decryption failure as well as its signature failure, like a file's content key. The
        // decryption failure of the extended attributes stays out of it: only their signature reaches it.
        var keyAuthor = GetKeyAuthor(
            decryptedLink,
            GetFailure(hashKey.Author),
            GetSignatureFailure(decryptedExtendedAttributes.Author));

        return new DecryptedFolder
        {
            Link = ToLink(decryptedLink, keyAuthor, invitationAuthor),
            HashKeyDecryptionError = hashKey.Error,
            ExtendedAttributes = decryptedExtendedAttributes.ExtendedAttributes,
            Secrets = new FolderSecrets(GetNodeSecrets(decryptedLink), hashKey.Value),
        };
    }

    public DecryptedFile DecryptFile(
        LinkDto link,
        FileDto file,
        ActiveRevisionDto activeRevision,
        NodeDecryptionSecrets secrets,
        ShareMembershipSummaryDto? membership,
        FileVerificationKeys verificationKeys)
    {
        var invitationAuthor = VerifyInviter(membership, verificationKeys.Inviter, secrets.ParentKey);

        var decryptedLink = LinkDecryption.Decrypt(link, secrets.ParentKey, verificationKeys.NodeAuthor, verificationKeys.NameAuthor);

        var contentKey = DecryptContentKey(
            decryptedLink.NodeKey,
            file.ContentKeyPacket,
            file.ContentKeySignature,
            decryptedLink.NodeAuthorKeys);

        // The content author is the outcome of verifying the extended attributes, and the revision signer when there are none.
        //
        // The Proton Drive Crypto V1 model does not allow verifying the content signature without an undue performance penalty until the
        // content has been downloaded. When the manifest signature fails to be verified, we return an error. When the extended attributes
        // signature can be validated, we can use it as an early proxy since the signature is made simultaneously to the manifest signature,
        // and they should either both pass, or both fail. In either case, we return an error once the manifest is computed, after
        // downloading the last block. The upcoming Crypto V2 model will close this gap by having a signature of a hash of the manifest which
        // can be checked ahead of time to establish authenticity, following which any hash mismatch is an integrity error.
        var extendedAttributes = ExtendedAttributesDecryption.Decrypt(
            activeRevision.ExtendedAttributes,
            decryptedLink.NodeKey,
            verificationKeys.ContentAuthor);

        var keyAuthor = GetKeyAuthor(decryptedLink, GetFailure(contentKey.Author), null);

        return new DecryptedFile
        {
            Link = ToLink(decryptedLink, keyAuthor, invitationAuthor),
            ContentKeyDecryptionError = contentKey.Error,
            ExtendedAttributes = extendedAttributes.ExtendedAttributes,
            ContentAuthor = extendedAttributes.Author,
            Secrets = new FileSecrets(GetNodeSecrets(decryptedLink), contentKey.Value),
        };
    }

    public NodeDecryptionSecrets GetNodeDecryptionSecretsOrThrow(FolderSecrets secrets, NodeUid folderUid, ProtonDriveError? keyError = null)
    {
        var parentKey = secrets.Node.Key ?? throw new InvalidOperationException(GetFolderKeyMessage(folderUid, keyError));

        return new NodeDecryptionSecrets(parentKey);
    }

    public FolderCreationPayload PrepareFolderCreation(
        NodeCreationSecrets secrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey,
        ReadOnlyMemory<byte>? extendedAttributes)
    {
        return NodeCreation.PrepareFolder(secrets, name, signingKey, extendedAttributes);
    }

    public AvailableNameLookupPayload PrepareAvailableNameLookup(AvailableNameLookupSecrets secrets, IReadOnlyList<ReadOnlyMemory<byte>> names)
    {
        var hashKey = secrets.HashKey;

        var nameHashDigests = new ReadOnlyMemory<byte>[names.Count];

        for (var index = 0; index < nameHashDigests.Length; ++index)
        {
            nameHashDigests[index] = NameEncryption.HashName(names[index].Span, hashKey.Span);
        }

        return new AvailableNameLookupPayload { NameHashDigests = nameHashDigests };
    }

    public NodeCreationSecrets GetNodeCreationSecretsOrThrow(FolderSecrets secrets, NodeUid parentUid)
    {
        var folderKey = secrets.Node.Key ?? throw new InvalidOperationException($"Folder key not available for {parentUid}");
        var hashKey = secrets.HashKey ?? throw new InvalidOperationException($"Folder hash key not available for {parentUid}");

        return new NodeCreationSecrets(folderKey, hashKey);
    }

    public AvailableNameLookupSecrets GetAvailableNameLookupSecretsOrThrow(FolderSecrets secrets, NodeUid parentUid)
    {
        var hashKey = secrets.HashKey ?? throw new InvalidOperationException($"Folder hash key not available for {parentUid}");

        return new AvailableNameLookupSecrets(hashKey);
    }

    public RenameSecrets GetRenameSecretsOrThrow(NodeSecrets secrets, NodeUid nodeUid)
    {
        var nameSessionKey = secrets.NameSessionKey ?? throw new InvalidOperationException($"Name session key not available for {nodeUid}");

        return new RenameSecrets(nameSessionKey);
    }

    public NodeMovePayload PrepareNodeMove(
        AddressSigningKey signingKey,
        MoveSecrets nodeSecrets,
        NodeCreationSecrets targetParentSecrets,
        NodeCreationSecrets currentParentSecrets,
        ReadOnlyMemory<byte> currentName,
        ReadOnlyMemory<byte> newName)
    {
        // Never disposed: the account client owns the key and may return the same key object to the next item.
        var signingPrivateKey = signingKey.Key;

        var reparenting = NodeReparenting.Prepare(
            nodeSecrets.NameSessionKey,
            nodeSecrets.PassphraseSessionKey,
            nodeSecrets.PassphraseForAnonymousMove,
            newName.Span,
            targetParentSecrets.FolderKey,
            signingPrivateKey);

        var nameHashDigest = NameEncryption.HashName(newName.Span, targetParentSecrets.HashKey.Span);
        var currentNameHashDigest = NameEncryption.HashName(currentName.Span, currentParentSecrets.HashKey.Span);

        return new NodeMovePayload
        {
            Name = reparenting.Name,
            Passphrase = reparenting.Passphrase,
            TargetNameHashDigest = nameHashDigest,
            CurrentNameHashDigest = currentNameHashDigest,
            PassphraseSignature = reparenting.PassphraseSignature,
            NodeIsSignedAnonymously = reparenting.PassphraseSignature is not null,
        };
    }

    public MoveSecrets GetMoveSecretsOrThrow(NodeSecrets secrets, NodeUid nodeUid)
    {
        var keys = NodeReparenting.GetReparentingKeysOrThrow(secrets, nodeUid);

        return new MoveSecrets(keys.NameSessionKey, keys.PassphraseSessionKey, keys.PassphraseForAnonymousMove);
    }

    private static string GetFolderKeyMessage(NodeUid folderUid, ProtonDriveError? keyError)
    {
        var message = new StringBuilder($"Folder key not available for {folderUid}");

        for (var error = keyError; error is not null; error = error.InnerError)
        {
            if (!string.IsNullOrEmpty(error.Message))
            {
                message.Append(": ").Append(error.Message);
            }
        }

        return message.ToString();
    }

    private static NodeSecrets GetNodeSecrets(LinkDecryptionOutput link)
    {
        var passphraseForAnonymousMove = link.Passphrase.Merge(
            x => link.NodeAuthorKeys.Author == Author.Anonymous ? (ReadOnlyMemory<byte>?)x.Data : null,
            _ => null);

        return new NodeSecrets(
            link.NodeKey.Merge(x => (PgpPrivateKey?)x, _ => null),
            link.Passphrase.Merge(x => (PgpSessionKey?)x.SessionKey, _ => null),
            link.NameSessionKey,
            passphraseForAnonymousMove);
    }

    private static DecryptedLink ToLink(
        LinkDecryptionOutput link,
        Result<Author, SignatureVerificationError> keyAuthor,
        Result<Author, SignatureVerificationError>? invitationAuthor)
    {
        return new DecryptedLink
        {
            Name = link.Name,
            NameAuthor = link.NameAuthor,
            KeyDecryptionError = link.KeyDecryptionError,
            KeyAuthor = keyAuthor,
            InvitationAuthor = invitationAuthor,
        };
    }

    // The key author is the first failure of: the key (its decryption, then the signature of its passphrase), then the parts that depend on
    // it, which are given in order. Without any, it is the node author. The claimed author is the node author in every case.
    private static Result<Author, SignatureVerificationError> GetKeyAuthor(
        LinkDecryptionOutput link,
        SignatureVerificationError? firstPartFailure,
        SignatureVerificationError? secondPartFailure)
    {
        if (link.KeyDecryptionError is { } keyDecryptionError)
        {
            return AuthorVerification.ToDecryptionFailedError(link.NodeAuthorKeys.Author, "Key decryption failed", keyDecryptionError.InnerError);
        }

        if (link.Passphrase.TryGetValueElseError(out var passphrase, out _) && passphrase.AuthorshipVerificationFailure is not null)
        {
            return AuthorVerification.ToAuthorResult(link.NodeAuthorKeys, passphrase.AuthorshipVerificationFailure);
        }

        var failure = firstPartFailure ?? secondPartFailure;

        return failure is not null ? failure : link.NodeAuthorKeys.Author;
    }

    private static SignatureVerificationError? GetFailure(Result<Author, SignatureVerificationError> author)
    {
        return author.TryGetError(out var error) ? error : null;
    }

    // The failure of a signature, which is none for a part that could not be decrypted.
    private static SignatureVerificationError? GetSignatureFailure(Result<Author, SignatureVerificationError> author)
    {
        return author.TryGetError(out var error) && error.Reason is not SignatureVerificationFailureReason.DecryptionFailed ? error : null;
    }

    /// <summary>
    /// Verifies the signature of the inviter over the membership share-passphrase key packet.
    /// Returns <see langword="null"/> when the signature is valid, or an
    /// <see cref="AuthorshipVerificationFailure"/> describing why it could not be verified.
    /// </summary>
    private static AuthorshipVerificationFailure? VerifyMembershipInviter(
        ReadOnlyMemory<byte>? keyPacket,
        PgpArmoredSignature? keyPacketSignature,
        AuthorKeys inviterKeys,
        PgpPrivateKey standInKey)
    {
        if (keyPacket is not { } packet || keyPacketSignature is not { } signature)
        {
            // The invitation carries no signature to verify against.
            return new AuthorshipVerificationFailure(SignatureVerificationFailureReason.NotSigned);
        }

        // When the keys of the inviter cannot verify, the signature is verified against the parent key anyway, to tell a signature that the
        // library cannot read from one that cannot be checked for lack of keys.
        var canVerify = AuthorVerification.CanVerify(inviterKeys);
        var verificationKeyRing = canVerify ? new PgpKeyRing(inviterKeys.Keys) : new PgpKeyRing(new List<PgpKey> { standInKey });

        try
        {
            using var verificationContext = PgpVerificationContext.Create(SharingInviterSigningContext);

            var verificationStatus = verificationKeyRing
                .Verify(packet.Span, signature.Decode().Span, PgpEncoding.None, verificationContext)
                .Status;

            return canVerify
                ? AuthorVerification.ToFailure(verificationStatus, inviterKeys, isSignaturePresent: true)
                : AuthorVerification.ToStandInFailure(verificationStatus, inviterKeys);
        }
        catch (Exception e)
        {
            return new AuthorshipVerificationFailure(SignatureVerificationFailureReason.VerificationError, e.ToProtonDriveError());
        }
    }

    private static PartDecryptionOutput<ReadOnlyMemory<byte>?> DecryptHashKey(
        PgpArmoredMessage encryptedHashKey,
        Result<PgpPrivateKey, DecryptionError> nodeKeyResult,
        AuthorKeys authorKeys)
    {
        // The hash key is not decrypted when the node key failed: its author has the key's error as inner error, and it has none of its own.
        if (!nodeKeyResult.TryGetValueElseError(out var nodeKey, out var keyError))
        {
            return new PartDecryptionOutput<ReadOnlyMemory<byte>?>(
                null,
                null,
                AuthorVerification.ToDecryptionFailedError(authorKeys.Author, "Hash key decryption failed", keyError));
        }

        try
        {
            var verificationKeyRing = GetContentKeyAndHashKeyVerificationKeyRing(nodeKey, authorKeys);
            var hashKey = AuthorVerification.DecryptMessage(
                encryptedHashKey,
                detachedSignatureOrNull: null,
                nodeKey,
                verificationKeyRing,
                authorKeys,
                out _,
                out var failure);

            return new PartDecryptionOutput<ReadOnlyMemory<byte>?>(hashKey, null, AuthorVerification.ToAuthorResult(authorKeys, failure));
        }
        catch (Exception e)
        {
            var libraryError = e.ToProtonDriveError();

            return new PartDecryptionOutput<ReadOnlyMemory<byte>?>(
                null,
                new DecryptionError("Hash key decryption failed", libraryError),
                AuthorVerification.ToDecryptionFailedError(authorKeys.Author, "Hash key decryption failed", libraryError));
        }
    }

    private static PgpKeyRing GetContentKeyAndHashKeyVerificationKeyRing(PgpPrivateKey nodeKey, AuthorKeys authorKeys)
    {
        var keys = new List<PgpKey>([nodeKey]);

        if (authorKeys.Author != Author.Anonymous)
        {
            keys.AddRange(authorKeys.Keys.Select(k => (PgpKey)k));
        }

        return new PgpKeyRing(keys);
    }

    private static PartDecryptionOutput<PgpSessionKey?> DecryptContentKey(
        Result<PgpPrivateKey, DecryptionError> nodeKeyResult,
        ReadOnlyMemory<byte> contentKeyPacket,
        PgpArmoredSignature? contentKeySignatureOrNull,
        AuthorKeys nodeAuthorKeys)
    {
        // The content key is not decrypted when the node key failed: its author has the key's error as inner error, and it has none of its own.
        if (!nodeKeyResult.TryGetValueElseError(out var nodeKey, out var keyError))
        {
            return new PartDecryptionOutput<PgpSessionKey?>(
                null,
                null,
                AuthorVerification.ToDecryptionFailedError(nodeAuthorKeys.Author, "Content key decryption failed", keyError));
        }

        PgpSessionKey contentKey;

        try
        {
            contentKey = nodeKey.DecryptSessionKey(contentKeyPacket.Span);
        }
        catch (Exception e)
        {
            var libraryError = e.ToProtonDriveError();

            return new PartDecryptionOutput<PgpSessionKey?>(
                null,
                new DecryptionError("Content key decryption failed", libraryError),
                AuthorVerification.ToDecryptionFailedError(nodeAuthorKeys.Author, "Content key decryption failed", libraryError));
        }

        var verificationKeyRing = GetContentKeyAndHashKeyVerificationKeyRing(nodeKey, nodeAuthorKeys);

        AuthorshipVerificationFailure? verificationFailure;

        try
        {
            // The ring holds the node key, so it can always verify; an absent signature is not signed, a present one that cannot be read is not.
            verificationFailure = contentKeySignatureOrNull is { } contentKeySignature
                ? AuthorVerification.ToFailure(
                    verificationKeyRing.Verify(contentKey.Export(), contentKeySignature.Decode().Span).Status,
                    nodeAuthorKeys,
                    isSignaturePresent: true)
                : AuthorVerification.ToFailure(PgpVerificationStatus.NotSigned, nodeAuthorKeys);
        }
        catch (Exception e)
        {
            verificationFailure = new AuthorshipVerificationFailure(SignatureVerificationFailureReason.VerificationError, e.ToProtonDriveError());
        }

        return new PartDecryptionOutput<PgpSessionKey?>(contentKey, null, AuthorVerification.ToAuthorResult(nodeAuthorKeys, verificationFailure));
    }

    private static Result<Author, SignatureVerificationError>? VerifyInviter(
        ShareMembershipSummaryDto? membership,
        AuthorKeys? inviterKeys,
        PgpPrivateKey standInKey)
    {
        if (membership is null)
        {
            return null;
        }

        var inviter = inviterKeys ?? throw new InvalidOperationException("The keys of the inviter are missing for a membership");

        var failure = VerifyMembershipInviter(
            membership.MemberSharePassphraseKeyPacket,
            membership.InviterSharePassphraseKeyPacketSignature,
            inviter,
            standInKey);

        return AuthorVerification.ToAuthorResult(inviter, failure);
    }

    private readonly struct PartDecryptionOutput<T>(
        T value,
        DecryptionError? error,
        Result<Author, SignatureVerificationError> author)
    {
        public T Value { get; } = value;
        public DecryptionError? Error { get; } = error;
        public Result<Author, SignatureVerificationError> Author { get; } = author;
    }
}
