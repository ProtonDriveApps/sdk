using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Telemetry;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Shares;

/// <summary>
/// Reports the failure of the verification of the passphrase of a share, once per share for the client that owns it: a log entry that names
/// the share, and a telemetry event. Neither contains the email address of the creator or decrypted data.
/// </summary>
internal sealed partial class ShareVerificationReporter(ProtonDriveClient client)
{
    private readonly ProtonDriveClient _client = client;
    private readonly ILogger _logger = client.Telemetry.GetLogger("Share verification");
    private readonly ConcurrentDictionary<ShareId, byte> _reportedShareIds = new();

    /// <summary>
    /// Reports a failed verification, unless the share was already reported. Nothing is reported for a verified share.
    /// </summary>
    /// <param name="shareId">The share whose passphrase was verified.</param>
    /// <param name="keyAuthor">The verification of the creator of the share.</param>
    /// <param name="creationTime">The creation time of the share, when the API gives it.</param>
    public void Report(ShareId shareId, Result<Author, UnverifiedAuthor> keyAuthor, DateTime? creationTime)
    {
        if (!keyAuthor.TryGetError(out var unverifiedAuthor) || !_reportedShareIds.TryAdd(shareId, 0))
        {
            return;
        }

        var classification = GetClassification(unverifiedAuthor.Exception.Reason);

        LogFailedVerification(shareId, classification);

        TelemetryRecorder.TryRecordShareVerificationError(_client, shareId.ToString(), creationTime, classification);
    }

    // The text that names the failure in logs and telemetry is its reason, and never contains an address or decrypted data. Every share carries
    // a passphrase signature, so "not signed" does not occur, and a share whose passphrase cannot be decrypted fails the operation, so
    // "decryption failed" does not occur either: neither may fail the decryption of a share, so they are classified as a verification error.
    private static string GetClassification(SignatureVerificationFailureReason? reason)
    {
        switch (reason)
        {
            case SignatureVerificationFailureReason.VerificationKeysUnavailable:
                return "verification keys unavailable";
            case SignatureVerificationFailureReason.NoVerificationKeys:
                return "no verification keys";
            case SignatureVerificationFailureReason.InvalidSignature:
                return "invalid signature";
            case SignatureVerificationFailureReason.VerificationError:
                return "verification error";
            default:
                Debug.Assert(false, $"The reason {reason} does not classify a share verification");
                return "verification error";
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Verification of the passphrase of share \"{ShareId}\" failed: {Classification}")]
    private partial void LogFailedVerification(ShareId shareId, string classification);
}
