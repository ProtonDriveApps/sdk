using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// The data could not be verified as written by its claimed author.
/// </summary>
/// <param name="Reason">Why the data could not be verified.</param>
/// <param name="Exception">The exception that prevented the verification, if there was one.</param>
internal readonly record struct AuthorshipVerificationFailure(SignatureVerificationFailureReason Reason, Exception? Exception = null);
