using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk.Telemetry;

/// <summary>
/// The signature of the passphrase of a share could not be verified against the keys of its creator. Unlike
/// <see cref="VerificationErrorEvent"/>, its subject is a share, and it has no creator of the item.
/// </summary>
public sealed class ShareVerificationErrorEvent : IMetricEvent
{
    public string Name => "verificationError";

    public EncryptedField Field { get; } = EncryptedField.ShareKey;

    /// <summary>
    /// When the share was created, which is only known when the API gives its creation time.
    /// </summary>
    public ItemRecency? Recency { get; init; }

    /// <summary>
    /// The classification of the failure, which never contains an email address or decrypted data.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// The ID of the share.
    /// </summary>
    public required string ShareId { get; init; }
}
