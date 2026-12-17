namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// The author of some data could not be verified. The original exception is the inner exception when one was caught.
/// </summary>
public sealed class SignatureVerificationException : ProtonDriveException
{
    public SignatureVerificationException()
        : this(null, null)
    {
    }

    public SignatureVerificationException(string? message)
        : this(message, null)
    {
    }

    public SignatureVerificationException(string? message, Exception? innerException)
        : base(string.IsNullOrEmpty(message) ? "Authorship could not be verified" : message, innerException)
    {
    }

    internal SignatureVerificationException(
        SignatureVerificationFailureReason reason,
        string? message = null,
        Exception? innerException = null)
        : base(GetMessage(reason, message), innerException)
    {
        Reason = reason;
    }

    /// <summary>
    /// Why the author could not be verified. It is null for an exception that was not built by the SDK from a verification.
    /// </summary>
    public SignatureVerificationFailureReason? Reason { get; }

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
