namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class VolumeCryptography : IVolumeCryptography
{
    public VolumeCreationPayload PrepareVolumeCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> rootFolderName)
    {
        return new VolumeCreationPayload { RootShare = RootShareCreation.Prepare(signingKey, rootFolderName) };
    }

    public PhotosVolumeCreationPayload PreparePhotosVolumeCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> rootFolderName)
    {
        return new PhotosVolumeCreationPayload { RootShare = RootShareCreation.Prepare(signingKey, rootFolderName) };
    }
}
