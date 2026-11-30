namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a photos volume, prepared before the API request that creates it.
/// </summary>
internal readonly struct PhotosVolumeCreationPayload
{
    public required RootShareCreationPayload RootShare { get; init; }
}
