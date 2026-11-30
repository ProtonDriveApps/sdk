namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a device, prepared before the API request that creates it.
/// </summary>
internal readonly struct DeviceCreationPayload
{
    public required RootShareCreationPayload RootShare { get; init; }
}
