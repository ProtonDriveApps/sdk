namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that hash the name and the content of a photo in the photos root folder: its hash key. They are neither serialized nor cached.
/// </summary>
/// <param name="hashKey">The key that hashes the names and the contents of the photos root folder.</param>
internal readonly struct PhotoContentHashingSecrets(ReadOnlyMemory<byte> hashKey)
{
    public ReadOnlyMemory<byte> HashKey { get; } = hashKey;
}
