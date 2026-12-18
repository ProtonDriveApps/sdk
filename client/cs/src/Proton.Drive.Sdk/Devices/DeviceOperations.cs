using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api.Devices;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Shares;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Devices;

internal static partial class DeviceOperations
{
    public static async IAsyncEnumerable<Device> EnumerateDevicesAsync(
        ProtonDriveClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var devices = await GetDeviceMetadataAsync(client, cancellationToken).ConfigureAwait(false);

        var devicesByRootFolderUid = devices.ToDictionary(device => device.RootFolderUid);

        var rootFolderResults = NodeOperations.EnumerateNodesAsync(client, devicesByRootFolderUid.Keys.ToAsyncEnumerable(), cancellationToken);

        await foreach (var rootFolderResult in rootFolderResults.ConfigureAwait(false))
        {
            Result<Node, Exception> result = rootFolderResult;

            // A missing root folder is skipped, any other failure is thrown.
            if (!result.GetValueUnlessMissing(out var node))
            {
                continue;
            }

            if (devicesByRootFolderUid.TryGetValue(node.Uid, out var device))
            {
                yield return ToDevice(device, node.Name);
            }
        }
    }

    public static async ValueTask<Device> CreateDeviceAsync(
        ProtonDriveClient client,
        string name,
        DeviceType deviceType,
        CancellationToken cancellationToken)
    {
        var myFilesFolder = await client.GetMyFilesFolderAsync(cancellationToken).ConfigureAwait(false);
        var volumeId = myFilesFolder.Uid.VolumeId;

        var membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, myFilesFolder.Uid, cancellationToken).ConfigureAwait(false);
        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);
        var creationPayload = client.Cryptography.Device.PrepareDeviceCreation(signingKey, NodeNameEncoding.GetBytes(name));

        var addressKeyId = membershipAddress.GetPrimaryKey().AddressKeyId;

        var request = GetCreationRequest(deviceType, membershipAddress.Id, addressKeyId, creationPayload);

        var response = await client.Api.Devices.CreateDeviceAsync(request, cancellationToken).ConfigureAwait(false);

#pragma warning disable CS0618 // Device.ShareId is deprecated but must still be populated
        return new Device
        {
            Uid = response.Device.Id,
            Type = deviceType,
            Name = name,
            RootFolderUid = new NodeUid(volumeId, response.Device.RootLinkId),
            CreationTime = DateTime.UtcNow,
            LastSyncTime = null,
            ShareId = response.Device.ShareId.ToString(),
        };
#pragma warning restore CS0618
    }

    public static async ValueTask<Device> RenameDeviceAsync(
        ProtonDriveClient client,
        DeviceUid deviceUid,
        string name,
        CancellationToken cancellationToken)
    {
        var device = await GetDeviceMetadataAsync(client, deviceUid, cancellationToken).ConfigureAwait(false);

        if (device.HasDeprecatedName)
        {
            var logger = client.Telemetry.GetLogger("Devices");
            LogRemovingDeprecatedName(logger);

            try
            {
                await client.Api.Devices.RemoveNameFromDeviceAsync(device.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                LogFailedToRemoveName(logger, exception);
            }
        }

        await RenameRootFolderAsync(client, device.ShareId, device.RootFolderUid, name, cancellationToken).ConfigureAwait(false);

        return ToDevice(device, name);
    }

    public static async ValueTask DeleteDeviceAsync(ProtonDriveClient client, DeviceUid deviceUid, CancellationToken cancellationToken)
    {
        await client.Api.Devices.DeleteDeviceAsync(deviceUid, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Renames the root folder of a device. A device's name lives on its root folder, which—being a root node—is
    /// renamed differently from a regular node: its name is encrypted with the device's share key and is not hashed
    /// (root nodes have no siblings). This is intentionally kept separate from <see cref="Proton.Drive.Sdk.Nodes.Move.NodeMoveOperation.MoveMultipleAsync"/>,
    /// which can only rename non-root nodes.
    /// </summary>
    private static async ValueTask RenameRootFolderAsync(
        ProtonDriveClient client,
        ShareId shareId,
        NodeUid rootFolderUid,
        string name,
        CancellationToken cancellationToken)
    {
        var rootSecrets = await NodeOperations.GetSecretsAsync(client, rootFolderUid, cancellationToken).ConfigureAwait(false);

        var renameSecrets = client.Cryptography.Node.GetRenameSecretsOrThrow(rootSecrets.NodeSecrets, rootFolderUid);

        // The root node's name is encrypted with the device's own (direct) share key, which also identifies the
        // membership address that owns the name signature.
        var (share, shareSecrets) = await ShareOperations.GetShareAsync(client, shareId, cancellationToken).ConfigureAwait(false);

        var membershipAddress = await client.Account.GetAddressAsync(share.MembershipAddressId, cancellationToken).ConfigureAwait(false);

        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);

        var renamePayload = client.Cryptography.Device.PrepareDeviceRename(shareSecrets, renameSecrets, NodeNameEncoding.GetBytes(name), signingKey);

        var request = new RenameLinkRequest
        {
            Name = renamePayload.Name,
            NameHashDigest = ReadOnlyMemory<byte>.Empty,
            NameSignatureEmailAddress = membershipAddress.EmailAddress,
            MediaType = null,
            OriginalNameHashDigest = ReadOnlyMemory<byte>.Empty,
        };

        await client.Api.Links.RenameAsync(rootFolderUid.VolumeId, rootFolderUid.LinkId, request, cancellationToken).ConfigureAwait(false);
    }

    private static DeviceCreationRequest GetCreationRequest(
        DeviceType deviceType,
        AddressId addressId,
        AddressKeyId addressKeyId,
        DeviceCreationPayload creationPayload)
    {
        return new DeviceCreationRequest
        {
            Device = new DeviceCreationDeviceDto
            {
                Type = deviceType,
                SyncState = 0,
            },
            Share = new DeviceCreationShareDto
            {
                AddressId = addressId,
                AddressKeyId = addressKeyId,
                Key = creationPayload.RootShare.ShareKey,
                Passphrase = creationPayload.RootShare.SharePassphrase,
                PassphraseSignature = creationPayload.RootShare.SharePassphraseSignature,
            },
            Link = new DeviceCreationLinkDto
            {
                Name = creationPayload.RootShare.FolderName,
                NodeKey = creationPayload.RootShare.FolderKey,
                NodePassphrase = creationPayload.RootShare.FolderPassphrase,
                NodePassphraseSignature = creationPayload.RootShare.FolderPassphraseSignature,
                NodeHashKey = creationPayload.RootShare.FolderHashKey,
            },
        };
    }

    private static async ValueTask<DeviceMetadata> GetDeviceMetadataAsync(ProtonDriveClient client, DeviceUid deviceUid, CancellationToken cancellationToken)
    {
        var devices = await GetDeviceMetadataAsync(client, cancellationToken).ConfigureAwait(false);

        return devices.FirstOrDefault(device => device.Id == deviceUid)
            ?? throw new ValidationException("Device not found");
    }

    private static async ValueTask<IReadOnlyList<DeviceMetadata>> GetDeviceMetadataAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var response = await client.Api.Devices.GetDevicesAsync(cancellationToken).ConfigureAwait(false);

        return response.Devices.Select(item => new DeviceMetadata
        {
            Id = item.Device.Id,
            Type = item.Device.Type,
            RootFolderUid = new NodeUid(item.Device.VolumeId, item.Share.RootLinkId),
            CreationTime = item.Device.CreationTime,
            LastSyncTime = item.Device.LastSyncTime,
            HasDeprecatedName = !string.IsNullOrEmpty(item.Share.Name),
            ShareId = item.Share.Id,
        }).ToList();
    }

    private static Device ToDevice(DeviceMetadata device, Result<string, Exception> name)
    {
#pragma warning disable CS0618 // Device.ShareId is deprecated but must still be populated
        return new Device
        {
            Uid = device.Id,
            Type = device.Type,
            Name = name,
            RootFolderUid = device.RootFolderUid,
            CreationTime = device.CreationTime,
            LastSyncTime = device.LastSyncTime,
            ShareId = device.ShareId.ToString(),
        };
#pragma warning restore CS0618
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Removing deprecated name from device")]
    private static partial void LogRemovingDeprecatedName(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to remove name from device")]
    private static partial void LogFailedToRemoveName(ILogger logger, Exception exception);
}
