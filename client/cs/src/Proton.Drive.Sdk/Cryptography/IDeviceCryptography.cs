namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of devices.
/// </summary>
internal interface IDeviceCryptography
{
    /// <summary>
    /// Prepares the cryptographic part of creating a device: generates the share of the device and its root folder, and encrypts the name of
    /// the device and the secrets, signed with the primary key of an address. Nothing is created by this call: the device is created by the
    /// API request that carries the result.
    /// </summary>
    /// <param name="signingKey">The primary key of the address that signs, which becomes the membership address of the share.</param>
    /// <param name="deviceName">The name of the device, which is the name of the root folder.</param>
    DeviceCreationPayload PrepareDeviceCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> deviceName);

    /// <summary>
    /// Prepares the cryptographic part of renaming a device: encrypts the new name of its root folder for the share of the device, which
    /// is not hashed, keeping the name session key of the root folder, signed with the primary key of an address. Nothing is changed by this
    /// call: the device is renamed by the API request that carries the result. <see cref="INodeCryptography.GetRenameSecretsOrThrow"/> checks that the root folder
    /// can be renamed.
    /// </summary>
    /// <param name="shareSecrets">The secrets of the share of the device.</param>
    /// <param name="rootFolderSecrets">The secrets that rename the root folder of the device.</param>
    /// <param name="name">The new name.</param>
    /// <param name="signingKey">The primary key of the address that signs.</param>
    DeviceRenamePayload PrepareDeviceRename(
        ShareSecrets shareSecrets,
        RenameSecrets rootFolderSecrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey);
}
