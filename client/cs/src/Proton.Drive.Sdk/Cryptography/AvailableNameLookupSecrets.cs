namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that look up which names are available in a folder: its hash key. They are neither serialized nor cached.
/// </summary>
/// <param name="hashKey">The key that hashes the names of the folder.</param>
internal readonly struct AvailableNameLookupSecrets(ReadOnlyMemory<byte> hashKey)
{
    public ReadOnlyMemory<byte> HashKey { get; } = hashKey;
}
