using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class ShareCryptography : IShareCryptography
{
    public DecryptedShare DecryptShare(
        PgpArmoredSecretKey lockedKey,
        PgpArmoredMessage passphrase,
        PgpArmoredSignature passphraseSignature,
        AddressDecryptionKeys decryptionKeys,
        AuthorKeys creatorKeys)
    {
        // FIXME use node if available instead of address key
        var passphraseBytes = new PgpPrivateKeyRing(decryptionKeys.Keys).Decrypt(passphrase.Decode().Span);

        var key = lockedKey.Decode().Unlock(passphraseBytes);

        var failure = VerifyPassphrase(passphraseBytes, passphraseSignature, creatorKeys, decryptionKeys);

        return new DecryptedShare
        {
            Secrets = new ShareSecrets(key),
            KeyAuthor = AuthorVerification.ToAuthorResult(creatorKeys, failure),
        };
    }

    /// <summary>
    /// Verifies the detached signature of the passphrase against the keys of the creator. An error raised by the verification is a
    /// verification error, which does not fail the decryption of the share. When the keys of the creator cannot verify, the signature is
    /// verified against the address keys that decrypt the share, to tell a signature that the library cannot read from one that cannot be
    /// checked for lack of keys.
    /// </summary>
    private static AuthorshipVerificationFailure? VerifyPassphrase(
        ReadOnlySpan<byte> passphrase,
        PgpArmoredSignature passphraseSignature,
        AuthorKeys creatorKeys,
        AddressDecryptionKeys standInKeys)
    {
        var canVerify = creatorKeys.Keys.Count > 0;
        var verificationKeyRing = canVerify
            ? new PgpKeyRing(creatorKeys.Keys)
            : new PgpKeyRing(standInKeys.Keys.Select(key => (PgpKey)key).ToList());

        try
        {
            var status = verificationKeyRing.Verify(passphrase, passphraseSignature.Decode().Span).Status;

            return canVerify
                ? AuthorVerification.ToFailure(status, creatorKeys, isSignaturePresent: true)
                : AuthorVerification.ToStandInFailure(status, creatorKeys);
        }
        catch (Exception e)
        {
            return new AuthorshipVerificationFailure(SignatureVerificationFailureReason.VerificationError, e.ToProtonDriveError());
        }
    }
}
