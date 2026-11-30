namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a volume, prepared before the API request that creates it.
/// </summary>
internal readonly struct VolumeCreationPayload
{
    public required RootShareCreationPayload RootShare { get; init; }
}
