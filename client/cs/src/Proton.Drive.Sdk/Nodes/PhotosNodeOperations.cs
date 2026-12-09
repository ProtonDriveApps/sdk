using System.Runtime.CompilerServices;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Api.Photos;
using Proton.Drive.Sdk.Shares;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes;

internal static class PhotosNodeOperations
{
    private const int TimelinePageSize = 500;

    public static async ValueTask<FolderNode> GetOrCreatePhotosFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var existingFolder = await TryGetExistingPhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);

        return existingFolder ?? await CreatePhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<FolderNode?> TryGetExistingPhotosFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        try
        {
            var (volumeDto, shareDto, linkDetailsDto) = await client.Api.Photos.GetRootShareAsync(cancellationToken).ConfigureAwait(false);

            await client.Cache.SetPhotosVolumeIdAsync(volumeDto.Id, cancellationToken).ConfigureAwait(false);

            var decryptedShare = await ShareOperations.DecryptShareAsync(
                client,
                shareDto.Id,
                creationTime: null,
                shareDto.MembershipAddressId,
                shareDto.Key,
                shareDto.Passphrase,
                shareDto.PassphraseSignature,
                shareDto.CreatorEmailAddress,
                cancellationToken).ConfigureAwait(false);

            var shareSecrets = decryptedShare.Secrets;

            await client.Cache.SetShareAsync(shareDto.Id, shareSecrets, cancellationToken).ConfigureAwait(false);

            var conversionResult = await DtoToMetadataConverter.ConvertDtoToNodeMetadataAsync(
                client,
                volumeDto.Id,
                linkDetailsDto,
                shareSecrets,
                cancellationToken).ConfigureAwait(false);

            await client.Cache.SetNodeAsync(conversionResult.Metadata.Node.Uid, conversionResult.Metadata.Secrets, cancellationToken).ConfigureAwait(false);

            return conversionResult.Metadata.GetFolderNodeOrThrow();
        }
        catch (ProtonApiException e) when (e.Code is DriveApiResponseCodes.DoesNotExist)
        {
            await client.Cache.SetPhotosVolumeIdAsync(null, cancellationToken).AsTask().ConfigureAwait(false);
            return null;
        }
    }

    public static async IAsyncEnumerable<PhotosTimelineItem> EnumeratePhotosTimelineAsync(
        ProtonDriveClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var anchorLinkId = default(LinkId?);

        do
        {
            var rootFolderNode = await GetOrCreatePhotosFolderAsync(client, cancellationToken).ConfigureAwait(false);

            var photosVolumeId = rootFolderNode.Uid.VolumeId;

            var request = new TimelinePhotoListRequest { VolumeId = photosVolumeId, PreviousPageLastLinkId = anchorLinkId };
            var response = await client.Api.Photos.GetTimelinePhotosAsync(request, cancellationToken).ConfigureAwait(false);

            anchorLinkId = response.Photos.Count == TimelinePageSize ? response.Photos[^1].Id : null;

            foreach (var photo in response.Photos)
            {
                yield return ToTimelineItem(photosVolumeId, photo);
            }
        } while (anchorLinkId is not null);
    }

    public static async IAsyncEnumerable<NodeUid> EnumerateAlbumNodeUidsAsync(
        ProtonDriveClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var volumeId = await VolumeOperations.TryGetPhotosVolumeIdAsync(client, cancellationToken).ConfigureAwait(false);

        if (volumeId is null)
        {
            // No photos volume means there are no albums to enumerate
            yield break;
        }

        var anchorId = default(LinkId?);

        do
        {
            var response = await client.Api.Photos.GetAlbumsAsync(volumeId.Value, anchorId, cancellationToken).ConfigureAwait(false);

            foreach (var album in response.Albums)
            {
                yield return new NodeUid(volumeId.Value, album.Id);
            }

            anchorId = response is { More: true, AnchorId: not null } ? response.AnchorId : null;
        } while (anchorId is not null);
    }

    public static async IAsyncEnumerable<AlbumItem> EnumerateAlbumAsync(
        ProtonDriveClient client,
        NodeUid albumUid,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var anchorId = default(LinkId?);

        do
        {
            var response = await client.Api.Photos
                .GetAlbumItemsAsync(albumUid.VolumeId, albumUid.LinkId, anchorId, cancellationToken).ConfigureAwait(false);

            foreach (var photo in response.Photos)
            {
                yield return ToAlbumItem(albumUid.VolumeId, photo);
            }

            anchorId = response is { More: true, AnchorId: not null } ? response.AnchorId : null;
        } while (anchorId is not null);
    }

    internal static PhotosTimelineItem ToTimelineItem(VolumeId volumeId, TimelinePhotoDto photo)
    {
        var photoUid = new NodeUid(volumeId, photo.Id);

        return new PhotosTimelineItem(photoUid, photo.CaptureTime)
        {
            ActiveRevisionUid = new RevisionUid(photoUid, photo.ActiveRevisionId),
            Tags = photo.Tags?.Where(tag => Enum.IsDefined(tag)).ToList(),
        };
    }

    internal static AlbumItem ToAlbumItem(VolumeId volumeId, AlbumItemDto photo)
    {
        var photoUid = new NodeUid(volumeId, photo.Id);

        return new AlbumItem(photoUid, photo.CaptureTime) { ActiveRevisionUid = new RevisionUid(photoUid, photo.ActiveRevisionId) };
    }

    private static async ValueTask<FolderNode> CreatePhotosFolderAsync(ProtonDriveClient client, CancellationToken cancellationToken)
    {
        var (_, _, folderNode) = await VolumeOperations.CreatePhotosVolumeAsync(client, cancellationToken).ConfigureAwait(false);

        return folderNode;
    }
}
