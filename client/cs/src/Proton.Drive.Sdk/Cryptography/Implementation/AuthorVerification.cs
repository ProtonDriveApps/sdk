using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// What verifying that data was written by its claimed author needs, over the <see cref="AuthorKeys"/> of the author: the decryption of a
/// message that verifies it, the claim and the keys to verify with.
/// </summary>
internal static class AuthorVerification
{
    /// <summary>
    /// Decrypts a message without verifying any signature, for an author that there is no key to verify with.
    /// </summary>
    public static ArraySegment<byte> DecryptMessageWithoutVerification(
        PgpArmoredMessage encryptedMessage,
        PgpPrivateKey decryptionKey,
        out PgpSessionKey sessionKey)
    {
        var message = encryptedMessage.Decode();

        sessionKey = decryptionKey.DecryptSessionKey(message.Span);

        return sessionKey.Decrypt(message.Span);
    }

    public static ArraySegment<byte> DecryptMessage(
        PgpArmoredMessage encryptedMessage,
        PgpArmoredSignature? detachedSignatureOrNull,
        PgpPrivateKey decryptionKey,
        PgpKeyRing verificationKeyRing,
        AuthorKeys authorKeys,
        out PgpSessionKey sessionKey,
        out AuthorshipVerificationFailure? authorshipVerificationFailure)
    {
        var message = encryptedMessage.Decode();

        sessionKey = decryptionKey.DecryptSessionKey(message.Span);

        if (detachedSignatureOrNull is not { } detachedSignature)
        {
            // An inline signature is part of the message: the library reads it as it decrypts, so decrypting without verifying fails the same
            // way when it cannot be read, and an error raised here is the caller's decryption failure.
            var inlinePlaintext = sessionKey.DecryptAndVerify(message.Span, verificationKeyRing, out var inlineResult);

            authorshipVerificationFailure = ToFailure(inlineResult.Status, authorKeys);

            return inlinePlaintext;
        }

        try
        {
            var plaintext = sessionKey.DecryptAndVerify(
                message.Span,
                detachedSignature.Decode().Span,
                verificationKeyRing,
                out var verificationResult);

            authorshipVerificationFailure = ToFailure(verificationResult.Status, authorKeys, isSignaturePresent: true);

            return plaintext;
        }
        catch (Exception verificationException)
        {
            // The check of the separately given signature raised an error: the message is decrypted again without it, and used if that
            // succeeds. If it fails, its error is the one to report, which the caller turns into a decryption failure.
            var plaintext = sessionKey.Decrypt(message.Span);

            authorshipVerificationFailure = new AuthorshipVerificationFailure(
                SignatureVerificationFailureReason.VerificationError,
                verificationException);

            return plaintext;
        }
    }

    /// <summary>
    /// Maps the status of a verification that returned one to why the author could not be verified, or to nothing when it was. The reason
    /// is the first that matches: not signed, then the keys of the author that could not be fetched, then a named author without keys,
    /// then an invalid signature. An anonymous author is verified against a fallback key, so it never lacks keys. A signature given separately from its value
    /// that is present and reported as not signed is one the library cannot read, which is a verification error whatever the keys.
    /// </summary>
    public static AuthorshipVerificationFailure? ToFailure(
        PgpVerificationStatus status,
        AuthorKeys authorKeys,
        bool isSignaturePresent = false)
    {
        if (status is PgpVerificationStatus.Ok)
        {
            return null;
        }

        if (status is PgpVerificationStatus.NotSigned)
        {
            return new AuthorshipVerificationFailure(
                isSignaturePresent ? SignatureVerificationFailureReason.VerificationError : SignatureVerificationFailureReason.NotSigned);
        }

        return new AuthorshipVerificationFailure(GetReasonWithoutVerifiableSignature(authorKeys) ?? SignatureVerificationFailureReason.InvalidSignature);
    }

    /// <summary>
    /// Maps the status of the verification of a present signature, given separately from its value, against a stand-in ring that holds a key
    /// of the user because the keys of the author cannot verify (they could not be fetched, a named author has none, or the author is
    /// anonymous). A signature reported as not signed is one the library cannot read, which is a verification error. Any other status says
    /// nothing about the signature, since the ring is not the author's, so the reason is the one of the keys.
    /// </summary>
    public static AuthorshipVerificationFailure ToStandInFailure(PgpVerificationStatus status, AuthorKeys authorKeys)
    {
        if (status is PgpVerificationStatus.NotSigned)
        {
            return new AuthorshipVerificationFailure(SignatureVerificationFailureReason.VerificationError);
        }

        return new AuthorshipVerificationFailure(GetReasonWithoutVerifiableSignature(authorKeys) ?? SignatureVerificationFailureReason.NoVerificationKeys);
    }

    /// <summary>
    /// Whether the keys of an author can verify a signature: they were fetched, and a named author has some.
    /// </summary>
    public static bool CanVerify(AuthorKeys authorKeys)
    {
        return GetReasonWithoutVerifiableSignature(authorKeys) is null && authorKeys.Author != Author.Anonymous;
    }

    /// <summary>
    /// The reason that the keys of an author give when they cannot verify anything: they could not be fetched, or a named author has
    /// none. It is null when the keys are usable, including for an anonymous author.
    /// </summary>
    public static SignatureVerificationFailureReason? GetReasonWithoutVerifiableSignature(AuthorKeys authorKeys)
    {
        if (authorKeys.FetchException is not null)
        {
            return SignatureVerificationFailureReason.VerificationKeysUnavailable;
        }

        return authorKeys.Author != Author.Anonymous && authorKeys.Keys.Count == 0
            ? SignatureVerificationFailureReason.NoVerificationKeys
            : null;
    }

    /// <summary>
    /// Builds the author result of data that was decrypted: the claimed author when it could be verified, otherwise the claimed author as
    /// an <see cref="UnverifiedAuthor"/> whose exception carries the reason.
    /// The inner exception is the one that fetching the keys of the author raised, if there was one, and otherwise the one that the verification raised.
    /// </summary>
    public static Result<Author, UnverifiedAuthor> ToAuthorResult(AuthorKeys authorKeys, AuthorshipVerificationFailure? failure)
    {
        if (failure is not { } verificationFailure)
        {
            return authorKeys.Author;
        }

        return new UnverifiedAuthor(
            authorKeys.Author,
            new SignatureVerificationException(
                verificationFailure.Reason,
                innerException: authorKeys.FetchException ?? verificationFailure.Exception));
    }

    /// <summary>
    /// Builds the author result of data that could not be decrypted.
    /// </summary>
    public static UnverifiedAuthor ToDecryptionFailedAuthor(Author claimedAuthor, string message, Exception? innerException = null)
    {
        return new UnverifiedAuthor(
            claimedAuthor,
            new SignatureVerificationException(SignatureVerificationFailureReason.DecryptionFailed, message, innerException));
    }

    public static PgpKeyRing GetKeyRing(AuthorKeys authorKeys, PgpPrivateKey anonymousFallbackKey)
    {
        return authorKeys.Author != Author.Anonymous ? new PgpKeyRing(authorKeys.Keys) : anonymousFallbackKey;
    }
}
