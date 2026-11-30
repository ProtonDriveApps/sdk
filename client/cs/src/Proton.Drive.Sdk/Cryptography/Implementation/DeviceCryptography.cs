using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class DeviceCryptography : IDeviceCryptography
{
    public DeviceCreationPayload PrepareDeviceCreation(AddressSigningKey signingKey, ReadOnlyMemory<byte> deviceName)
    {
        return new DeviceCreationPayload { RootShare = RootShareCreation.Prepare(signingKey, deviceName) };
    }

    public DeviceRenamePayload PrepareDeviceRename(
        ShareSecrets shareSecrets,
        RenameSecrets rootFolderSecrets,
        ReadOnlyMemory<byte> name,
        AddressSigningKey signingKey)
    {
        var shareKey = shareSecrets.Key;
        var nameSessionKey = rootFolderSecrets.NameSessionKey;

        // A device's name lives on its root folder. Root nodes have no siblings, so their name is encrypted with the
        // (context) share key rather than a parent folder key, and it is not hashed.
        return new DeviceRenamePayload { Name = PgpArmoredMessage.Encode(NameEncryption.Encrypt(name.Span, shareKey, nameSessionKey, signingKey.Key)) };
    }
}
