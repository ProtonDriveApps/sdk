using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Decrypts the name, the passphrase and the key of a link, verifying who wrote them.
/// </summary>
internal static class LinkDecryption
{
    public static LinkDecryptionOutput Decrypt(LinkDto link, PgpPrivateKey parentKey, AuthorKeys nodeAuthorKeys, AuthorKeys nameAuthorKeys)
    {
        // A link without a parent is a share root, or a photo that is only in albums: an anonymous author signed it with no key of the parent
        // to verify with, so it is not checked against the key that decrypts it. Each of the two signatures is decided on its own author.
        var hasNoParent = link.ParentId is null;

        var name = DecryptName(link.Name, parentKey, nameAuthorKeys, hasNoParent);
        var passphraseResult = DecryptPassphrase(parentKey, link.Passphrase, link.PassphraseSignature, nodeAuthorKeys, hasNoParent);

        var nodeKeyResult = UnlockNodeKey(link.Key, passphraseResult);

        return new LinkDecryptionOutput
        {
            Passphrase = passphraseResult,
            NodeAuthorKeys = nodeAuthorKeys,
            NodeKey = nodeKeyResult,
            NameSessionKey = name.SessionKey,
            Name = name.Name,
            NameAuthor = name.Author,
        };
    }

    private static Result<PhasedDecryptionOutput<ReadOnlyMemory<byte>>, DecryptionError> DecryptPassphrase(
        PgpPrivateKey parentNodeKey,
        PgpArmoredMessage encryptedPassphrase,
        PgpArmoredSignature? signature,
        AuthorKeys authorKeys,
        bool hasNoParent)
    {
        try
        {
            if (hasNoParent && authorKeys.Author == Author.Anonymous)
            {
                var unverifiedPassphrase = AuthorVerification.DecryptMessageWithoutVerification(
                    encryptedPassphrase,
                    parentNodeKey,
                    out var unverifiedSessionKey);

                return new PhasedDecryptionOutput<ReadOnlyMemory<byte>>(unverifiedSessionKey, unverifiedPassphrase);
            }

            var passphrase = AuthorVerification.DecryptMessage(
                encryptedPassphrase,
                signature,
                parentNodeKey,
                AuthorVerification.GetKeyRing(authorKeys, parentNodeKey),
                authorKeys,
                out var sessionKey,
                out var author);

            return new PhasedDecryptionOutput<ReadOnlyMemory<byte>>(sessionKey, passphrase, author);
        }
        catch (Exception e)
        {
            return new DecryptionError("Key decryption failed", e.ToProtonDriveError());
        }
    }

    private static Result<PgpPrivateKey, DecryptionError> UnlockNodeKey(
        PgpArmoredSecretKey lockedKey,
        Result<PhasedDecryptionOutput<ReadOnlyMemory<byte>>, DecryptionError> passphraseResult)
    {
        // The key is the passphrase and what it unlocks, which has one failure: when the passphrase fails, the node key is not unlocked.
        if (!passphraseResult.TryGetValueElseError(out var passphrase, out var error))
        {
            return error;
        }

        try
        {
            return lockedKey.Decode().Unlock(passphrase.Data.Span);
        }
        catch (Exception e)
        {
            return new DecryptionError("Key decryption failed", e.ToProtonDriveError());
        }
    }

    private static NameDecryptionOutput DecryptName(
        PgpArmoredMessage encryptedName,
        PgpPrivateKey parentNodeKey,
        AuthorKeys authorKeys,
        bool hasNoParent)
    {
        try
        {
            if (hasNoParent && authorKeys.Author == Author.Anonymous)
            {
                var unverifiedNameBytes = AuthorVerification.DecryptMessageWithoutVerification(encryptedName, parentNodeKey, out var unverifiedSessionKey);

                return new NameDecryptionOutput(
                    unverifiedSessionKey,
                    (ReadOnlyMemory<byte>)unverifiedNameBytes,
                    AuthorVerification.ToAuthorResult(authorKeys, failure: null));
            }

            var nameBytes = AuthorVerification.DecryptMessage(
                encryptedName,
                detachedSignatureOrNull: null,
                parentNodeKey,
                AuthorVerification.GetKeyRing(authorKeys, parentNodeKey),
                authorKeys,
                out var sessionKey,
                out var failure);

            return new NameDecryptionOutput(sessionKey, (ReadOnlyMemory<byte>)nameBytes, AuthorVerification.ToAuthorResult(authorKeys, failure));
        }
        catch (Exception e)
        {
            var libraryError = e.ToProtonDriveError();

            return new NameDecryptionOutput(
                null,
                new DecryptionError("Name decryption failed", libraryError),
                AuthorVerification.ToDecryptionFailedError(authorKeys.Author, "Name decryption failed", libraryError));
        }
    }

    private readonly struct NameDecryptionOutput(
        PgpSessionKey? sessionKey,
        Result<ReadOnlyMemory<byte>, DecryptionError> name,
        Result<Author, SignatureVerificationError> author)
    {
        public PgpSessionKey? SessionKey { get; } = sessionKey;
        public Result<ReadOnlyMemory<byte>, DecryptionError> Name { get; } = name;
        public Result<Author, SignatureVerificationError> Author { get; } = author;
    }
}
