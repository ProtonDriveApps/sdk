using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Telemetry;

internal static class TelemetryRecorder
{
    /// <summary>
    /// Attempts to record decryption error events for a degraded node with multiple failed fields.
    /// </summary>
    public static void TryRecordDecryptionError(
        ProtonDriveClient client,
        NodeUid nodeUid,
        LinkDto link,
        ActiveRevisionDto? activeRevision,
        IReadOnlyDictionary<EncryptedField, ProtonDriveError> failedFields)
    {
        try
        {
            var events = TelemetryEventFactory.CreateDecryptionErrorEvents(
                nodeUid,
                link,
                activeRevision,
                failedFields);

            foreach (var @event in events)
            {
                client.Telemetry.RecordMetric(@event);
            }
        }
        catch
        {
            // Do nothing - telemetry failures should not break the main flow
        }
    }

    /// <summary>
    /// Attempts to record the failure of the verification of the passphrase of a share.
    /// </summary>
    public static void TryRecordShareVerificationError(ProtonDriveClient client, string shareId, DateTime? creationTime, string? error)
    {
        try
        {
            var @event = TelemetryEventFactory.CreateShareVerificationErrorEvent(shareId, creationTime, error);

            client.Telemetry.RecordMetric(@event);
        }
        catch
        {
            // Do nothing - telemetry failures should not break the main flow
        }
    }

    /// <summary>
    /// Attempts to record a verification error event using a node UID.
    /// </summary>
    public static void TryRecordVerificationError(
        ProtonDriveClient client,
        NodeUid nodeUid,
        EncryptedField field,
        DateTime creationTime,
        bool thirdParty,
        bool sdk,
        string? error)
    {
        try
        {
            var @event = TelemetryEventFactory.CreateVerificationErrorEvent(nodeUid, field, creationTime, thirdParty, sdk, error);

            client.Telemetry.RecordMetric(@event);
        }
        catch
        {
            // Do nothing - telemetry failures should not break the main flow
        }
    }
}
