using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Photos;
using Proton.Drive.Sdk.Api.Volumes;
using Proton.Drive.Sdk.Api.Volumes.Events;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Events;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Shares;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Volumes;

internal static partial class VolumeOperations
{
    private const string RootFolderName = "root";
    private const int TrashPageSize = 500;

    public static async ValueTask<(Volume Volume, Share Share, FolderNode RootFolder)> CreateVolumeAsync(
        ProtonDriveClient client,
        CancellationToken cancellationToken)
    {
        var defaultAddress = await client.Account.GetCurrentUserDefaultAddressAsync(cancellationToken).ConfigureAwait(false);

        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(defaultAddress.Id, cancellationToken).ConfigureAwait(false);

        var creationPayload = client.Cryptography.Volume.PrepareVolumeCreation(signingKey, NodeNameEncoding.GetBytes(RootFolderName));

        var addressKeyId = defaultAddress.GetPrimaryKey().AddressKeyId;

        var request = GetCreationRequest(defaultAddress.Id, addressKeyId, creationPayload);

        var response = await client.Api.Volumes.CreateVolumeAsync(request, cancellationToken).ConfigureAwait(false);

        var volume = new Volume(response.Volume);

        var share = new Share(volume.RootShareId, volume.RootFolderId, defaultAddress.Id, ShareType.Main);

        var rootFolder = new FolderNode
        {
            Uid = volume.RootFolderId,
            ParentUid = null,
            Name = RootFolderName,
            NameAuthor = new Author { EmailAddress = defaultAddress.EmailAddress },
            KeyAuthor = new Author { EmailAddress = defaultAddress.EmailAddress },
            CreationTime = DateTime.UtcNow,
            OwnedBy = new OwnedBy(EmailAddress: defaultAddress.EmailAddress),
            IsShared = false,
            IsSharedByUrl = false,
            DirectRole = MemberRole.Admin,
            Errors = [],
        };

        var rootFolderSecrets = new FileOrFolderSecrets(null, creationPayload.RootShare.RootFolderSecrets);

        await client.Cache.SetMainVolumeIdAsync(volume.Id, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetVolumeOwnerAsync(volume.Id, rootFolder.OwnedBy, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetShareAsync(volume.RootShareId, creationPayload.RootShare.ShareSecrets, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetNodeAsync(volume.RootFolderId, rootFolderSecrets, cancellationToken).ConfigureAwait(false);

        return (volume, share, rootFolder);
    }

    public static async IAsyncEnumerable<NodeUid> EnumerateTrashAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var pageIndex = 0;
        var mustTryMoreResults = true;

        while (mustTryMoreResults)
        {
            var response = await client.Api.Trash.GetTrashAsync(volumeId, TrashPageSize, pageIndex, cancellationToken).ConfigureAwait(false);

            var numberOfItems = 0;

            foreach (var linkId in response.TrashByShare.SelectMany(shareTrash => shareTrash.LinkIds))
            {
                ++numberOfItems;

                yield return new NodeUid(volumeId, linkId);
            }

            mustTryMoreResults = numberOfItems >= TrashPageSize;

            ++pageIndex;
        }
    }

    public static async ValueTask<(Volume Volume, Share Share, FolderNode RootFolder)> CreatePhotosVolumeAsync(
        ProtonDriveClient client,
        CancellationToken cancellationToken)
    {
        var defaultAddress = await client.Account.GetCurrentUserDefaultAddressAsync(cancellationToken).ConfigureAwait(false);

        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(defaultAddress.Id, cancellationToken).ConfigureAwait(false);

        var creationPayload = client.Cryptography.Volume.PreparePhotosVolumeCreation(signingKey, NodeNameEncoding.GetBytes(RootFolderName));

        var addressKeyId = defaultAddress.GetPrimaryKey().AddressKeyId;

        var request = GetPhotosVolumeCreationRequest(defaultAddress.Id, addressKeyId, creationPayload);

        var response = await client.Api.Photos.CreateVolumeAsync(request, cancellationToken).ConfigureAwait(false);

        var volume = new Volume(response.Volume);

        var share = new Share(volume.RootShareId, volume.RootFolderId, defaultAddress.Id, ShareType.Photos);

        var rootFolder = new FolderNode
        {
            Uid = volume.RootFolderId,
            ParentUid = null,
            Name = RootFolderName,
            NameAuthor = new Author { EmailAddress = defaultAddress.EmailAddress },
            KeyAuthor = new Author { EmailAddress = defaultAddress.EmailAddress },
            CreationTime = DateTime.UtcNow,
            OwnedBy = new OwnedBy(EmailAddress: defaultAddress.EmailAddress),
            IsShared = false,
            IsSharedByUrl = false,
            DirectRole = MemberRole.Admin,
            Errors = [],
        };

        var rootFolderSecrets = new FileOrFolderSecrets(null, creationPayload.RootShare.RootFolderSecrets);

        await client.Cache.SetPhotosVolumeIdAsync(volume.Id, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetVolumeOwnerAsync(volume.Id, rootFolder.OwnedBy, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetShareAsync(volume.RootShareId, creationPayload.RootShare.ShareSecrets, cancellationToken).ConfigureAwait(false);
        await client.Cache.SetNodeAsync(volume.RootFolderId, rootFolderSecrets, cancellationToken).ConfigureAwait(false);

        return (volume, share, rootFolder);
    }

    public static async ValueTask EmptyTrashAsync(ProtonDriveClient client, VolumeId volumeId, CancellationToken cancellationToken)
    {
        await client.Api.Trash.EmptyAsync(volumeId, cancellationToken).ConfigureAwait(false);
    }

    public static ValueTask<VolumeId?> TryGetMainVolumeIdAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        return client.Cache.GetOrCreateMainVolumeIdAsync(
            async ct =>
            {
                var myFilesFolder = await NodeOperations.TryGetExistingMyFilesFolderAsync(client, ct).ConfigureAwait(false);

                return myFilesFolder?.Uid.VolumeId;
            },
            cancellationToken);
    }

    public static ValueTask<VolumeId?> TryGetPhotosVolumeIdAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        return client.Cache.GetOrCreatePhotosVolumeIdAsync(
            async ct =>
            {
                var photosFolder = await PhotosNodeOperations.TryGetExistingPhotosFolderAsync(client, ct).ConfigureAwait(false);

                return photosFolder?.Uid.VolumeId;
            },
            cancellationToken);
    }

    public static async ValueTask<bool> IsOwnVolumeAsync(ProtonDriveClient client, VolumeId volumeId, CancellationToken cancellationToken)
    {
        var mainVolumeId = await TryGetMainVolumeIdAsync(client, cancellationToken).ConfigureAwait(false);

        if (mainVolumeId is not null && volumeId == mainVolumeId.Value)
        {
            return true;
        }

        var photosVolumeId = await TryGetPhotosVolumeIdAsync(client, cancellationToken).ConfigureAwait(false);

        return photosVolumeId is not null && volumeId == photosVolumeId.Value;
    }

    public static async IAsyncEnumerable<DriveEvent> EnumerateEventsAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        DriveEventId? cursorEventIdOrNull,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (cursorEventIdOrNull is not { } cursorEventId)
        {
            var latestVolumeEventResponse = await client.Api.Volumes.GetLatestEventAsync(volumeId, cancellationToken).ConfigureAwait(false);
            yield return new EventsCursorAdvancedEvent(latestVolumeEventResponse.EventId);
            yield break;
        }

        while (true)
        {
            VolumeEventListResponse? volumeEventsResponse = null;

            try
            {
                volumeEventsResponse = await client.Api.Volumes.GetEventsAsync(volumeId, cursorEventId, cancellationToken).ConfigureAwait(false);
            }
            catch (ProtonApiException e) when (ErrorMeansAccessLost(e))
            {
                LogEventsNoLongerAccessible(client.Telemetry.GetLogger("Volumes"), volumeId, e.Code);

                // Yielding is not allowed in a catch block: the null response is handled below.
            }

            if (volumeEventsResponse is null)
            {
                yield return new EventsScopeAccessLostEvent(cursorEventId);
                yield break;
            }

            if (volumeEventsResponse.RefreshRequired)
            {
                yield return new EventsContinuityLostEvent(volumeEventsResponse.LastEventId);
                yield break;
            }

            if (volumeEventsResponse.Events.Count == 0)
            {
                if (volumeEventsResponse.LastEventId != cursorEventId)
                {
                    yield return new EventsCursorAdvancedEvent(volumeEventsResponse.LastEventId);
                }

                yield break;
            }

            foreach (var volumeEvent in volumeEventsResponse.Events)
            {
                yield return volumeEvent.ToDriveEvent(volumeId);
            }

            if (!volumeEventsResponse.MoreEntriesExist)
            {
                yield break;
            }

            cursorEventId = volumeEventsResponse.LastEventId;
        }
    }

    private static bool ErrorMeansAccessLost(ProtonApiException exception)
    {
        return exception is
        {
            TransportCode: (int)HttpStatusCode.UnprocessableEntity,
            Code: DriveApiResponseCodes.NotEnoughPermissions or DriveApiResponseCodes.DoesNotExist,
        };
    }

    private static VolumeCreationRequest GetCreationRequest(AddressId addressId, AddressKeyId addressKeyId, VolumeCreationPayload creationPayload)
    {
        return new VolumeCreationRequest
        {
            AddressId = addressId,
            AddressKeyId = addressKeyId,
            ShareKey = creationPayload.RootShare.ShareKey,
            SharePassphrase = creationPayload.RootShare.SharePassphrase,
            SharePassphraseSignature = creationPayload.RootShare.SharePassphraseSignature,
            FolderName = creationPayload.RootShare.FolderName,
            FolderKey = creationPayload.RootShare.FolderKey,
            FolderPassphrase = creationPayload.RootShare.FolderPassphrase,
            FolderPassphraseSignature = creationPayload.RootShare.FolderPassphraseSignature,
            FolderHashKey = creationPayload.RootShare.FolderHashKey,
        };
    }

    private static PhotosVolumeCreationRequest GetPhotosVolumeCreationRequest(
        AddressId addressId,
        AddressKeyId addressKeyId,
        PhotosVolumeCreationPayload creationPayload)
    {
        return new PhotosVolumeCreationRequest
        {
            Share = new PhotosVolumeShareCreationParameters
            {
                AddressId = addressId,
                AddressKeyId = addressKeyId,
                Key = creationPayload.RootShare.ShareKey,
                Passphrase = creationPayload.RootShare.SharePassphrase,
                PassphraseSignature = creationPayload.RootShare.SharePassphraseSignature,
            },
            Link = new PhotosVolumeLinkCreationParameters
            {
                Name = creationPayload.RootShare.FolderName,
                NodeKey = creationPayload.RootShare.FolderKey,
                NodePassphrase = creationPayload.RootShare.FolderPassphrase,
                NodePassphraseSignature = creationPayload.RootShare.FolderPassphraseSignature,
                NodeHashKey = creationPayload.RootShare.FolderHashKey,
            },
        };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Events of volume {VolumeId} are no longer accessible (response code {ResponseCode})")]
    private static partial void LogEventsNoLongerAccessible(ILogger logger, VolumeId volumeId, int responseCode);
}
