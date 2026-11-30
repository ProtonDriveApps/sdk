namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Why the author of some data could not be verified. When several apply, the first that matches in the order of the members of this
/// enumeration, with <see cref="DecryptionFailed"/> before all the others, is the reason.
/// </summary>
public enum SignatureVerificationFailureReason
{
    /// <summary>
    /// The data carries no signature.
    /// </summary>
    NotSigned,

    /// <summary>
    /// The keys of the claimed author could not be retrieved.
    /// </summary>
    VerificationKeysUnavailable,

    /// <summary>
    /// The claimed author is a named author or inviter that has no keys, or an inviter that is anonymous.
    /// </summary>
    NoVerificationKeys,

    /// <summary>
    /// The signature does not verify: it was made by another key, with another signing context, or the data was altered.
    /// </summary>
    InvalidSignature,

    /// <summary>
    /// The verification itself raised an error.
    /// </summary>
    VerificationError,

    /// <summary>
    /// The signed data could not be decrypted, so its signature could not be checked.
    /// </summary>
    DecryptionFailed,
}
