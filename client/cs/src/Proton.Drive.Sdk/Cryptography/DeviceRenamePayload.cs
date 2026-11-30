using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of renaming a device, prepared before the API request that renames it: the new name of its root folder, encrypted
/// for the share. The name is not hashed, since root folders have no siblings.
/// </summary>
internal readonly struct DeviceRenamePayload
{
    public required PgpArmoredMessage Name { get; init; }
}
