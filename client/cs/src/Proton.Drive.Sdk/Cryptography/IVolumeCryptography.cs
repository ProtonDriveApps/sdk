namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of volumes.
/// </summary>
internal interface IVolumeCryptography
{
    /// <summary>
    /// Prepares the cryptographic part of creating a volume: generates the share of the volume and its root folder, and encrypts the name
    /// and the secrets, signed with the primary key of an address. Nothing is created by this call: the volume is created by the API request
    /// that carries the result.
    /// </summary>
    /// <param name="signingKey">The primary key of the address that signs, which becomes the membership address of the share.</param>
    /// <param name="rootFolderName">The name of the root folder.</param>
    VolumeCreationPayload PrepareVolumeCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> rootFolderName);

    /// <summary>
    /// Prepares the cryptographic part of creating a photos volume: generates the share of the volume and its root folder, and encrypts the
    /// name and the secrets, signed with the primary key of an address. Nothing is created by this call: the volume is created by the API
    /// request that carries the result.
    /// </summary>
    /// <param name="signingKey">The primary key of the address that signs, which becomes the membership address of the share.</param>
    /// <param name="rootFolderName">The name of the root folder.</param>
    PhotosVolumeCreationPayload PreparePhotosVolumeCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> rootFolderName);
}
