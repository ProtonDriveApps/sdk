namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of searching for the duplicates of a photo in the photos root folder, prepared before the API request that
/// searches: the hash of the name.
/// </summary>
internal readonly struct DuplicateSearchPayload
{
    /// <summary>
    /// The keyed hash of the name of the photo, with which the API looks the name up.
    /// </summary>
    public required ReadOnlyMemory<byte> NameHashDigest { get; init; }
}
