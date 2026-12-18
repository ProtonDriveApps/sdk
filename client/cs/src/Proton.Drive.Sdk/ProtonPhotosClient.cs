using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Events;
using Proton.Drive.Sdk.Http;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Drive.Sdk.Nodes.Upload.Verification;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;
using Proton.Sdk.Configuration;
using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk;

[Experimental("Photos")]
public sealed class ProtonPhotosClient
{
    // The types of shared items exposed by the Photos client.
    private static readonly ShareTargetType[] ShareTargetTypes =
        [ShareTargetType.Photo, ShareTargetType.Album];

    public ProtonPhotosClient(
        IHttpClientFactory httpClientFactory,
        IProtonAccountClient accountClient,
        IFeatureFlagProvider featureFlagProvider,
        ITelemetry telemetry,
        ProtonDriveClientOptions? creationParameters = null)
    {
        var cache = ProtonDriveClient.CreateCache(creationParameters?.SecondLevelCache);

        var httpClientFactoryDecorator = new SdkHttpClientFactoryDecorator(httpClientFactory, creationParameters?.BindingsLanguage);
        var defaultApiHttpClient = httpClientFactoryDecorator.CreateClientWithTimeout(
            creationParameters?.DefaultApiTimeoutSecondsOverride ?? ProtonApiDefaults.DefaultTimeoutSeconds);
        var storageApiHttpClient = httpClientFactoryDecorator.CreateClientWithTimeout(
            creationParameters?.StorageApiTimeoutSecondsOverride ?? ProtonDriveDefaults.StorageApiTimeoutSeconds);
        var api = new DriveApiClients(defaultApiHttpClient, storageApiHttpClient);
        var cryptography = new DriveCryptography();

        DriveClient = new ProtonDriveClient(
            accountClient,
            api,
            cache,
            new BlockVerifierFactory(defaultApiHttpClient, cryptography),
            featureFlagProvider,
            telemetry,
            creationParameters?.Uid,
            creationParameters?.DegreeOfBlockTransferParallelismOverride,
            nodeProviderFactory: client => new NodeProvider(client, api.Photos.GetDetailsAsync),
            cryptography: cryptography);
    }

    internal ProtonPhotosClient(ProtonDriveClient driveClient)
    {
        DriveClient = driveClient;
    }

    internal ProtonDriveClient DriveClient { get; }

    [Experimental("TryTransferQueuing")]
    public async ValueTask<FileUploader?> TryGetFileUploaderAsync(
        string name,
        string mediaType,
        long size,
        PhotosFileUploadMetadata metadata,
        bool overrideExistingDraftByOtherClient,
        CancellationToken cancellationToken)
    {
        var requestTimestamp = DriveClient.TimeProvider.GetTimestamp();
        var photosRoot = await PhotosNodeOperations.GetOrCreatePhotosFolderAsync(DriveClient, cancellationToken).ConfigureAwait(false);

        var draftProvider = new NewFileDraftProvider(DriveClient, photosRoot.Uid, name, mediaType, overrideExistingDraftByOtherClient);

        return FileUploader.TryCreate(DriveClient, requestTimestamp, draftProvider, photosRoot.Uid, size, metadata);
    }

    public async ValueTask<FileUploader> GetFileUploaderAsync(
        string name,
        string mediaType,
        long size,
        PhotosFileUploadMetadata metadata,
        bool overrideExistingDraftByOtherClient,
        CancellationToken cancellationToken)
    {
        var requestTimestamp = DriveClient.TimeProvider.GetTimestamp();
        var photosRoot = await PhotosNodeOperations.GetOrCreatePhotosFolderAsync(DriveClient, cancellationToken).ConfigureAwait(false);

        var draftProvider = new NewFileDraftProvider(DriveClient, photosRoot.Uid, name, mediaType, overrideExistingDraftByOtherClient);

        return await GetFileUploaderAsync(requestTimestamp, draftProvider, photosRoot.Uid, size, metadata, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Looks up the duplicates of local photos in the timeline, in batches, streaming one result per query as soon as it is known.
    /// <paramref name="matchTypes"/> chooses which kinds of existing photos count as duplicates. A photo of any other kind is ignored.
    /// <paramref name="computeContentSha1"/> receives the <see cref="PhotoDuplicateQuery.QueryId"/> and is called only for
    /// photos whose content has to be compared, that is, when an active, trashed or deleted photo with the same name exists and
    /// its type is in <paramref name="matchTypes"/>. An unfinished upload matches on its name alone.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="matchTypes"/> is empty.</exception>
    public IAsyncEnumerable<PhotoDuplicateResult> FindDuplicatesAsync(
        IReadOnlyList<PhotoDuplicateQuery> queries,
        IReadOnlySet<PhotoDuplicateMatchType> matchTypes,
        Func<string, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> computeContentSha1,
        CancellationToken cancellationToken)
    {
        if (matchTypes.Count == 0)
        {
            throw new ArgumentException("At least one match type is required.", nameof(matchTypes));
        }

        return PhotoOperations.FindDuplicatesAsync(DriveClient, queries, matchTypes, computeContentSha1, cancellationToken);
    }

    public ValueTask<Node?> GetNodeAsync(NodeUid nodeUid, CancellationToken cancellationToken)
    {
        return NodeOperations.TryGetNodeAsync(DriveClient, nodeUid, cancellationToken);
    }

    /// <summary>
    /// Gets the nodes with the given UIDs, yielding one result per requested UID, in no guaranteed order.
    /// </summary>
    /// <remarks>
    /// A node that does not exist or is not accessible to the user is a failure holding a <see cref="NodeNotFoundException"/> carrying the UID of the node.
    /// Check the exception of the failure itself, not its inner exception.
    /// Any other exception means that the node could not be read, for example because an ancestor is missing or a decryption failed, and the node may
    /// still exist: do not treat it as deleted. A failure of one node does not stop the enumeration. A failure of the request for a whole batch, and
    /// cancellation, are thrown.
    /// </remarks>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Node, Exception>> EnumerateNodesAsync(
        IAsyncEnumerable<NodeUid> nodeUids,
        CancellationToken cancellationToken = default)
    {
        return NodeOperations.EnumerateNodesAsync(DriveClient, nodeUids, cancellationToken);
    }

    public IAsyncEnumerable<PhotosTimelineItem> EnumerateTimelineAsync(CancellationToken cancellationToken)
    {
        return PhotosNodeOperations.EnumeratePhotosTimelineAsync(DriveClient, cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateAlbumNodeUidsAsync(CancellationToken cancellationToken)
    {
        return PhotosNodeOperations.EnumerateAlbumNodeUidsAsync(DriveClient, cancellationToken);
    }

    public IAsyncEnumerable<AlbumItem> EnumerateAlbumAsync(NodeUid albumUid, CancellationToken cancellationToken)
    {
        return PhotosNodeOperations.EnumerateAlbumAsync(DriveClient, albumUid, cancellationToken);
    }

    [Experimental("TryTransferQueuing")]
    public PhotosFileDownloader? TryGetPhotosDownloader(NodeUid photoUid)
    {
        return PhotosFileDownloader.TryCreate(this, photoUid);
    }

    public async ValueTask<PhotosFileDownloader> GetPhotosDownloaderAsync(NodeUid photoUid, CancellationToken cancellationToken)
    {
        return await PhotosFileDownloader.CreateAsync(this, photoUid, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Enumerates the thumbnails of the given revisions, yielding one result per distinct revision UID, in no particular order.
    /// </summary>
    /// <remarks>
    /// The success of a revision holds the decrypted thumbnail data and its failure holds the exception that caused it, a
    /// <see cref="ThumbnailNotFoundException"/> when no thumbnail is available for the revision. A failure of one revision does not stop the enumeration.
    /// Requires a back-end with the revision thumbnails endpoint. Revision UIDs issued by the SDK are always well formed:
    /// a hand-made or corrupted one with a malformed revision ID ends the enumeration with the back-end's validation error.
    /// </remarks>
    /// <param name="revisionUids">The UIDs of the revisions, such as the active revision of a photo node or of a timeline or album item.</param>
    /// <param name="thumbnailType">The type of thumbnail to get.</param>
    /// <param name="cancellationToken">The token to cancel the enumeration.</param>
    public IAsyncEnumerable<IdentifiedResult<RevisionUid, ReadOnlyMemory<byte>, Exception>> EnumerateThumbnailsAsync(
        IEnumerable<RevisionUid> revisionUids,
        ThumbnailType thumbnailType = ThumbnailType.Thumbnail,
        CancellationToken cancellationToken = default)
    {
        return FileOperations.EnumerateThumbnailsAsync(DriveClient, revisionUids, thumbnailType, cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateSharedNodeUidsAsync(CancellationToken cancellationToken = default)
    {
        return Shares.SharingOperations.EnumerateSharedNodeUidsAsync(
            DriveClient,
            VolumeOperations.TryGetPhotosVolumeIdAsync,
            cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateSharedWithMeNodeUidsAsync(CancellationToken cancellationToken = default)
    {
        return EnumerateSharedWithMeNodeUidsAsync(DriveClient, cancellationToken);
    }

    /// <inheritdoc cref="ProtonDriveClient.ReportRecentlyAccessedAsync"/>
    public ValueTask ReportRecentlyAccessedAsync(
        IEnumerable<RecentlyAccessedReportItem> items,
        CancellationToken cancellationToken)
    {
        return RecentlyAccessedOperations.ReportPhotosAsync(DriveClient, items, cancellationToken);
    }

    public ValueTask LeaveSharedNodeAsync(NodeUid nodeUid, CancellationToken cancellationToken)
    {
        return Shares.SharingOperations.LeaveSharedNodeAsync(DriveClient, nodeUid, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> TrashNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.TrashAsync(DriveClient, uids, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> DeleteNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.DeleteFromTrashAsync(DriveClient, uids, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> RestoreNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.RestoreFromTrashAsync(DriveClient, uids, cancellationToken);
    }

    public IAsyncEnumerable<DriveEvent> EnumerateEventsAsync(
        DriveEventScopeId eventScopeId,
        DriveEventId? cursorEventId,
        CancellationToken cancellationToken = default)
    {
        return DriveClient.EnumerateEventsAsync(eventScopeId, cursorEventId, cancellationToken);
    }

    public async IAsyncEnumerable<NodeUid> EnumerateTrashNodeUidsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var volumeId = await VolumeOperations.TryGetPhotosVolumeIdAsync(DriveClient, cancellationToken).ConfigureAwait(false);

        if (volumeId is null)
        {
            // Nothing to enumerate if the main volume doesn't exist
            yield break;
        }

        await foreach (var item in VolumeOperations.EnumerateTrashAsync(DriveClient, volumeId.Value, cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    public async ValueTask EmptyTrashAsync(CancellationToken cancellationToken)
    {
        var volumeId = await VolumeOperations.TryGetPhotosVolumeIdAsync(DriveClient, cancellationToken).ConfigureAwait(false);

        if (volumeId is null)
        {
            // Nothing to do if the photos volume doesn't exist
            return;
        }

        await VolumeOperations.EmptyTrashAsync(DriveClient, volumeId.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds and removes tags (including favorite) on the given photos.</summary>
    /// <remarks>
    /// Favoriting a photo not yet in the user's timeline (in an album, or shared from another volume) re-encrypts it
    /// and its related photos for the timeline root, so the server attaches it to the timeline while favoriting it.
    /// </remarks>
    /// <returns>An asynchronous stream with one result per photo, yielded as its update completes, which indicates its success or failure.</returns>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> UpdatePhotosAsync(
        IReadOnlyList<PhotoTagsUpdate> updates,
        CancellationToken cancellationToken)
    {
        return PhotoOperations.UpdatePhotosAsync(DriveClient, updates, cancellationToken);
    }

    /// <summary>Copies the given photos into the user's own timeline, keeping them even if the originals stop being shared.</summary>
    /// <remarks>
    /// Same-volume photos are moved into the timeline root; cross-volume photos (e.g. from a shared-with-me album) are
    /// copied. A photo already in the timeline is reported as a per-node error.
    /// </remarks>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> SavePhotosToTimelineAsync(
        IReadOnlyList<NodeUid> photoUids,
        CancellationToken cancellationToken)
    {
        return PhotoOperations.SavePhotosToTimelineAsync(DriveClient, photoUids, cancellationToken);
    }

    /// <summary>Adds the given photos to an album, keeping them in their current location as well.</summary>
    /// <remarks>
    /// Same-volume photos are added directly to the album; cross-volume photos (e.g. from a shared-with-me album or
    /// another user's timeline) are copied. A photo already in the album is reported as a per-node error.
    /// </remarks>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> AddPhotosToAlbumAsync(
        NodeUid albumUid,
        IReadOnlyList<NodeUid> photoUids,
        CancellationToken cancellationToken)
    {
        return PhotoOperations.AddPhotosToAlbumAsync(DriveClient, albumUid, photoUids, cancellationToken);
    }

    /// <summary>Removes the given photos from an album, without deleting the photos themselves.</summary>
    /// <remarks>
    /// A photo that is also in the timeline stays there; a photo that exists only in the album is trashed by the server.
    /// One result is yielded per photo. A failed request is reported as a failure for every photo it carried, and a
    /// photo from a different volume than the album is reported as a validation failure without being sent.
    /// </remarks>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> RemovePhotosFromAlbumAsync(
        NodeUid albumUid,
        IReadOnlyList<NodeUid> photoUids,
        CancellationToken cancellationToken)
    {
        return PhotoOperations.RemovePhotosFromAlbumAsync(DriveClient, albumUid, photoUids, cancellationToken);
    }

    /// <summary>Renames an album and/or sets its cover photo, returning the updated album.</summary>
    /// <remarks>Providing neither a name nor a cover photo changes nothing and returns the album as it is.</remarks>
    public ValueTask<AlbumNode> UpdateAlbumAsync(NodeUid albumUid, string? name, NodeUid? coverPhotoUid, CancellationToken cancellationToken)
    {
        return PhotoOperations.UpdateAlbumAsync(DriveClient, albumUid, name, coverPhotoUid, cancellationToken);
    }

    /// <summary>Permanently deletes an album; see <see cref="PhotoOperations.DeleteAlbumAsync"/> for the <paramref name="force"/>/<paramref name="saveToTimeline"/> semantics.</summary>
    public ValueTask DeleteAlbumAsync(NodeUid albumUid, bool force, bool saveToTimeline, CancellationToken cancellationToken)
    {
        return PhotoOperations.DeleteAlbumAsync(DriveClient, albumUid, force, saveToTimeline, cancellationToken);
    }

    /// <summary>Creates a new, empty album at the root of the photos volume.</summary>
    public ValueTask<AlbumNode> CreateAlbumAsync(string name, CancellationToken cancellationToken)
    {
        return PhotoOperations.CreateAlbumAsync(DriveClient, name, cancellationToken);
    }

    internal ValueTask<FolderNode> GetPhotosRootAsync(CancellationToken cancellationToken)
    {
        return PhotosNodeOperations.GetOrCreatePhotosFolderAsync(DriveClient, cancellationToken);
    }

    private static async IAsyncEnumerable<NodeUid> EnumerateSharedWithMeNodeUidsAsync(
        ProtonDriveClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var nodeUids = Shares.SharingOperations.EnumerateSharedWithMeNodeUidsAsync(client, ShareTargetTypes, cancellationToken);

        await foreach (var nodeUid in nodeUids.ConfigureAwait(false))
        {
            yield return nodeUid;
        }

        // Shared albums are not (yet) returned by the shared-with-me endpoint, so they are
        // enumerated from a dedicated endpoint. Mirrors the JS sharing apiService.
        await foreach (var albumUid in PhotoOperations.EnumerateSharedWithMeAlbumUidsAsync(client, cancellationToken).ConfigureAwait(false))
        {
            yield return albumUid;
        }
    }

    private async ValueTask<FileUploader> GetFileUploaderAsync(
        long requestTimestamp,
        IRevisionDraftProvider revisionDraftProvider,
        NodeUid telemetryContextNodeUid,
        long size,
        PhotosFileUploadMetadata metadata,
        CancellationToken cancellationToken)
    {
        return await FileUploader.CreateAsync(
            DriveClient,
            requestTimestamp,
            revisionDraftProvider,
            telemetryContextNodeUid,
            size,
            metadata,
            cancellationToken).ConfigureAwait(false);
    }
}
