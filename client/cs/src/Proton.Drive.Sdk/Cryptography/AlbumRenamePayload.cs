using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of renaming an album, prepared before the API request that renames it: the new name, encrypted for the parent
/// folder, and its keyed hash, with which the API looks the name up among its siblings.
/// </summary>
internal readonly struct AlbumRenamePayload
{
    public required PgpArmoredMessage Name { get; init; }

    public required ReadOnlyMemory<byte> NameHashDigest { get; init; }
}
