using Proton.Cryptography.Pgp;
using Proton.Sdk;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal static class ExtendedAttributesDecryption
{
    private const string DecryptionFailedMessage = "Extended attributes decryption failed";

    public static ExtendedAttributesDecryptionOutput Decrypt(
        PgpArmoredMessage? encryptedExtendedAttributes,
        Result<PgpPrivateKey, DecryptionError> nodeKeyResult,
        AuthorKeys authorKeys)
    {
        if (encryptedExtendedAttributes is null)
        {
            return new ExtendedAttributesDecryptionOutput
            {
                ExtendedAttributes = Result<ReadOnlyMemory<byte>?, DecryptionError>.Success(null),
                Author = authorKeys.Author,
            };
        }

        // Extended attributes are not decrypted when the node key failed: they have the key's error, which is their only cause of failure.
        if (!nodeKeyResult.TryGetValueElseError(out var nodeKey, out var keyError))
        {
            return new ExtendedAttributesDecryptionOutput
            {
                ExtendedAttributes = keyError,
                Author = AuthorVerification.ToDecryptionFailedError(authorKeys.Author, DecryptionFailedMessage, keyError),
            };
        }

        ArraySegment<byte> serializedExtendedAttributes;
        AuthorshipVerificationFailure? authorshipVerificationFailure;
        try
        {
            serializedExtendedAttributes = AuthorVerification.DecryptMessage(
                encryptedExtendedAttributes.Value,
                detachedSignatureOrNull: null,
                nodeKey,
                AuthorVerification.GetKeyRing(authorKeys, nodeKey),
                authorKeys,
                out _,
                out authorshipVerificationFailure);
        }
        catch (Exception e)
        {
            var libraryError = e.ToProtonDriveError();

            return new ExtendedAttributesDecryptionOutput
            {
                ExtendedAttributes = new DecryptionError(DecryptionFailedMessage, libraryError),
                Author = AuthorVerification.ToDecryptionFailedError(authorKeys.Author, DecryptionFailedMessage, libraryError),
            };
        }

        return new ExtendedAttributesDecryptionOutput
        {
            ExtendedAttributes = (ReadOnlyMemory<byte>?)(ReadOnlyMemory<byte>)serializedExtendedAttributes,
            Author = AuthorVerification.ToAuthorResult(authorKeys, authorshipVerificationFailure),
        };
    }
}
