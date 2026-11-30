namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of asking the API which of some candidate names are available in a folder, prepared before the API request: the
/// keyed hashes of the names, which are what the request carries.
/// </summary>
internal readonly struct AvailableNameLookupPayload
{
    /// <summary>
    /// The keyed hash of each candidate name, in the order of the candidate names. Two names that have the same hash have the same entry.
    /// </summary>
    public required IReadOnlyList<ReadOnlyMemory<byte>> NameHashDigests { get; init; }
}
