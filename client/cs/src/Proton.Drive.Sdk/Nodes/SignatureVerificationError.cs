using System.Text.Json.Serialization;
using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Nodes;

[method: JsonConstructor]
public sealed class SignatureVerificationError(Author claimedAuthor, string? message = null, ProtonDriveError? innerError = null)
    : ProtonDriveError(message, innerError)
{
    public SignatureVerificationError(
        Author claimedAuthor,
        PgpVerificationStatus? verificationStatus = null,
        string? message = null,
        ProtonDriveError? innerError = null)
        : this(claimedAuthor, GetMessage(verificationStatus, message), innerError)
    {
    }

    internal SignatureVerificationError(
        Author claimedAuthor,
        SignatureVerificationFailureReason reason,
        string? message = null,
        ProtonDriveError? innerError = null)
        : this(claimedAuthor, GetMessage(reason, message), innerError)
    {
        Reason = reason;
    }

    public Author ClaimedAuthor { get; } = claimedAuthor;

    /// <summary>
    /// Why the author could not be verified. It is null for an error that was not built by the SDK from a verification.
    /// </summary>
    public SignatureVerificationFailureReason? Reason { get; }

    private static string GetMessage(PgpVerificationStatus? verificationStatus, string? message)
    {
        if (!string.IsNullOrEmpty(message))
        {
            return message;
        }

        return verificationStatus is not null
            ? $"Could not verify the author of this item: {verificationStatus}"
            : "Authorship could not be verified";
    }

    private static string GetMessage(SignatureVerificationFailureReason reason, string? message)
    {
        if (!string.IsNullOrEmpty(message))
        {
            return message;
        }

        return reason switch
        {
            SignatureVerificationFailureReason.NotSigned => "Missing signature",
            SignatureVerificationFailureReason.VerificationKeysUnavailable => "Verification keys could not be retrieved",
            SignatureVerificationFailureReason.NoVerificationKeys => "Verification keys are not available",
            SignatureVerificationFailureReason.InvalidSignature => "Signature verification failed",
            SignatureVerificationFailureReason.VerificationError => "Signature could not be verified",
            SignatureVerificationFailureReason.DecryptionFailed => throw new ArgumentException(
                "A message is required when the reason is a decryption failure, since the messages of decryption failures depend on what was decrypted",
                nameof(message)),
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown reason"),
        };
    }
}
