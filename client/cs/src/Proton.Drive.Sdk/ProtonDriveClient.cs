using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.IO;
using Proton.Drive.Sdk.Account;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Caching;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Devices;
using Proton.Drive.Sdk.Events;
using Proton.Drive.Sdk.Http;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Move;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Drive.Sdk.Nodes.Upload.Verification;
using Proton.Drive.Sdk.Shares;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Api;
using Proton.Sdk.Configuration;
using Proton.Sdk.Telemetry;

namespace Proton.Drive.Sdk;

public sealed partial class ProtonDriveClient
{
    private const int DefaultDegreeOfBlockTransferParallelism = 6;
    private const int MaxDegreeOfThumbnailDownloadParallelism = 8;

    // The types of shared items exposed by the Drive client.
    private static readonly ShareTargetType[] ShareTargetTypes =
        [ShareTargetType.Folder, ShareTargetType.File, ShareTargetType.ProtonVendor];

    private readonly HttpClient? _defaultApiHttpClient;

    public ProtonDriveClient(
        IHttpClientFactory httpClientFactory,
        IProtonAccountClient accountClient,
        IFeatureFlagProvider featureFlagProvider,
        ITelemetry telemetry,
        ProtonDriveClientOptions? options = null)
        : this(CreationParameters.Create(httpClientFactory, accountClient, featureFlagProvider, telemetry, options))
    {
    }

    internal ProtonDriveClient(
        IProtonAccountClient accountClient,
        IDriveApiClients api,
        IDriveCache cache,
        IBlockVerifierFactory blockVerifierFactory,
        IFeatureFlagProvider featureFlagProvider,
        ITelemetry telemetry,
        string? uid = null,
        int? degreeOfBlockTransferParallelism = null,
#if PROTON_DRIVE_SEARCH
        Proton.Sdk.Storage.IBinaryKeyValueStore? searchIndexStore = null,
#endif
        Func<ProtonDriveClient, INodeProvider>? nodeProviderFactory = null,
        HttpClient? defaultApiHttpClient = null,
        IDriveCryptography? cryptography = null)
    {
        Uid = uid ?? Guid.NewGuid().ToString();
        _defaultApiHttpClient = defaultApiHttpClient;

        Account = accountClient;
        AccountKeyProvider = new AccountKeyProvider(accountClient);
        Cryptography = cryptography ?? new DriveCryptography();
        Api = api;
        Cache = cache;
        BlockVerifierFactory = blockVerifierFactory;
        Telemetry = telemetry;
        FeatureFlagProvider = featureFlagProvider;
        ShareVerificationReporter = new ShareVerificationReporter(this);

        NodeProvider = nodeProviderFactory?.Invoke(this) ?? new NodeProvider(this, api.Links.GetDetailsAsync);

        var maxDegreeOfBlockTransferParallelism = degreeOfBlockTransferParallelism ?? DefaultDegreeOfBlockTransferParallelism;

        DownloadQueue = new TransferQueue(maxDegreeOfBlockTransferParallelism, telemetry.GetLogger("Download queue"));
        UploadQueue = new TransferQueue(maxDegreeOfBlockTransferParallelism, telemetry.GetLogger("Upload queue"));
        ThumbnailDownloadQueue = new TransferQueue(MaxDegreeOfThumbnailDownloadParallelism, telemetry.GetLogger("Thumbnail download queue"));

        BlockDownloader = new BlockDownloader(this);
        ThumbnailBlockDownloader = new BlockDownloader(this);
        RevisionUploadBackendFactory = new RevisionUploadBackendFactory(this);

#if PROTON_DRIVE_SEARCH
        _searchIndexStore = searchIndexStore;
#endif
    }

    private ProtonDriveClient(CreationParameters parameters)
        : this(
            parameters.AccountClient,
            parameters.Api,
            parameters.Cache,
            parameters.BlockVerifierFactory,
            parameters.FeatureFlagProvider,
            parameters.Telemetry,
            parameters.Uid,
            parameters.DegreeOfBlockTransferParallelism,
#if PROTON_DRIVE_SEARCH
            searchIndexStore: parameters.SearchIndexStore,
#endif
            nodeProviderFactory: null,
            defaultApiHttpClient: parameters.DefaultApiHttpClient,
            cryptography: parameters.Cryptography)
    {
    }

    internal static RecyclableMemoryStreamManager MemoryStreamManager { get; } =
        new(new RecyclableMemoryStreamManager.Options { BlockSize = DriveCryptography.MinimumBufferBlockSize });

    internal HttpClient? DefaultApiHttpClient => _defaultApiHttpClient;

    internal string Uid { get; }

    internal IProtonAccountClient Account { get; }
    internal AccountKeyProvider AccountKeyProvider { get; }
    internal IDriveCryptography Cryptography { get; }
    internal IDriveApiClients Api { get; }
    internal IDriveCache Cache { get; }
    internal IBlockVerifierFactory BlockVerifierFactory { get; }
    internal ITelemetry Telemetry { get; }
    internal IFeatureFlagProvider FeatureFlagProvider { get; }
    internal ShareVerificationReporter ShareVerificationReporter { get; }

    internal INodeProvider NodeProvider { get; }

    internal TransferQueue UploadQueue { get; }
    internal TransferQueue DownloadQueue { get; }
    internal TransferQueue ThumbnailDownloadQueue { get; }

    internal int TargetBlockSize { get; set; } = RevisionWriter.DefaultBlockSize;

    // The clock behind the upload performance measurements; swapped in tests to make the timings deterministic.
    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    internal BlockDownloader BlockDownloader { get; }
    internal BlockDownloader ThumbnailBlockDownloader { get; }
    internal RevisionUploadBackendFactory RevisionUploadBackendFactory { get; }

    internal Func<string, IEnumerable<string>> GetAlternateFileNames { get; } = AlternateFileNameGenerator.GetFileNames;
    internal Func<string, IEnumerable<string>> GetAlternateFolderNames { get; } = AlternateFileNameGenerator.GetFolderNames;

    public ValueTask<FolderNode> GetMyFilesFolderAsync(CancellationToken cancellationToken)
    {
        return NodeOperations.GetOrCreateMyFilesFolderAsync(this, cancellationToken);
    }

    public ValueTask<Node?> GetNodeAsync(NodeUid nodeUid, CancellationToken cancellationToken)
    {
        return NodeOperations.TryGetNodeAsync(this, nodeUid, cancellationToken);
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
        return NodeOperations.EnumerateNodesAsync(this, nodeUids, cancellationToken);
    }

    public ValueTask<FolderNode> CreateFolderAsync(NodeUid parentId, string name, DateTimeOffset? lastModificationTime, CancellationToken cancellationToken)
    {
        return FolderOperations.CreateAsync(this, parentId, name, lastModificationTime, cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateFolderChildrenNodeUidsAsync(NodeUid folderId, CancellationToken cancellationToken = default)
    {
        return FolderOperations.EnumerateChildrenAsync(this, folderId, cancellationToken);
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
    /// <param name="revisionUids">The UIDs of the revisions, such as the active revision of a file node.</param>
    /// <param name="type">The type of thumbnail to get.</param>
    /// <param name="cancellationToken">The token to cancel the enumeration.</param>
    public IAsyncEnumerable<IdentifiedResult<RevisionUid, ReadOnlyMemory<byte>, Exception>> EnumerateThumbnailsAsync(
        IEnumerable<RevisionUid> revisionUids,
        ThumbnailType type,
        CancellationToken cancellationToken = default)
    {
        return FileOperations.EnumerateThumbnailsAsync(this, revisionUids, type, cancellationToken);
    }

    [Experimental("TryTransferQueuing")]
    public FileUploader? TryGetFileUploader(
        NodeUid parentFolderUid,
        string name,
        string mediaType,
        long size,
        FileUploadMetadata metadata,
        bool overrideExistingDraftByOtherClient)
    {
        var requestTimestamp = TimeProvider.GetTimestamp();
        var draftProvider = new NewFileDraftProvider(this, parentFolderUid, name, mediaType, overrideExistingDraftByOtherClient);

        return FileUploader.TryCreate(this, requestTimestamp, draftProvider, parentFolderUid, size, metadata);
    }

    public async ValueTask<FileUploader> GetFileUploaderAsync(
        NodeUid parentFolderUid,
        string name,
        string mediaType,
        long size,
        FileUploadMetadata metadata,
        bool overrideExistingDraftByOtherClient,
        CancellationToken cancellationToken)
    {
        var requestTimestamp = TimeProvider.GetTimestamp();
        var draftProvider = new NewFileDraftProvider(this, parentFolderUid, name, mediaType, overrideExistingDraftByOtherClient);

        return await FileUploader.CreateAsync(this, requestTimestamp, draftProvider, parentFolderUid, size, metadata, cancellationToken)
            .ConfigureAwait(false);
    }

    [Experimental("TryTransferQueuing")]
    public FileUploader? TryGetFileRevisionUploader(
        RevisionUid currentActiveRevisionUid,
        long size,
        FileUploadMetadata metadata)
    {
        var requestTimestamp = TimeProvider.GetTimestamp();
        var draftProvider = new NewRevisionDraftProvider(this, currentActiveRevisionUid.NodeUid, currentActiveRevisionUid.RevisionId);

        return FileUploader.TryCreate(this, requestTimestamp, draftProvider, currentActiveRevisionUid.NodeUid, size, metadata);
    }

    public async ValueTask<FileUploader> GetFileRevisionUploaderAsync(
        RevisionUid currentActiveRevisionUid,
        long size,
        FileUploadMetadata metadata,
        CancellationToken cancellationToken)
    {
        var requestTimestamp = TimeProvider.GetTimestamp();
        var draftProvider = new NewRevisionDraftProvider(this, currentActiveRevisionUid.NodeUid, currentActiveRevisionUid.RevisionId);

        return await FileUploader.CreateAsync(this, requestTimestamp, draftProvider, currentActiveRevisionUid.NodeUid, size, metadata, cancellationToken)
            .ConfigureAwait(false);
    }

    [Experimental("TryTransferQueuing")]
    public FileDownloader? TryGetFileDownloader(RevisionUid revisionUid)
    {
        return FileDownloader.TryCreate(this, revisionUid);
    }

    public async ValueTask<FileDownloader> GetFileDownloaderAsync(RevisionUid revisionUid, CancellationToken cancellationToken)
    {
        return await FileDownloader.CreateAsync(this, revisionUid, cancellationToken).ConfigureAwait(false);
    }

    // FIXME: unit tests, including name collision cases
    public ValueTask<string> GetAvailableNameAsync(NodeUid parentUid, string name, AvailableNameTarget target, CancellationToken cancellationToken)
    {
        return NodeOperations.GetAvailableNameAsync(this, parentUid, name, target, cancellationToken);
    }

    /// <summary>
    /// Moves multiple nodes, setting their parent folder and names to the target values.
    /// </summary>
    /// <param name="requestItems">Items for each node involved in the operation, describing their current and target values.</param>
    /// <param name="targetParentUid">The unique identifier of the parent folder that the nodes should have after the operation.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>An asynchronous stream with one result per node, which indicates the success or failure of its move.</returns>
    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> MoveNodesAsync(
        IEnumerable<NodeMoveItem> requestItems,
        NodeUid targetParentUid,
        CancellationToken cancellationToken)
    {
        return NodeMoveOperation.MoveMultipleAsync(this, requestItems, targetParentUid, cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateSharedNodeUidsAsync(CancellationToken cancellationToken = default)
    {
        return SharingOperations.EnumerateSharedNodeUidsAsync(this, VolumeOperations.TryGetMainVolumeIdAsync, cancellationToken);
    }

    public IAsyncEnumerable<NodeUid> EnumerateSharedWithMeNodeUidsAsync(CancellationToken cancellationToken = default)
    {
        return SharingOperations.EnumerateSharedWithMeNodeUidsAsync(this, ShareTargetTypes, cancellationToken);
    }

    /// <summary>
    /// Reports that nodes were recently accessed by the user.
    /// </summary>
    /// <param name="items">Nodes that were accessed, optionally with their access times.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public ValueTask ReportRecentlyAccessedAsync(
        IEnumerable<RecentlyAccessedReportItem> items,
        CancellationToken cancellationToken)
    {
        return RecentlyAccessedOperations.ReportDriveAsync(this, items, cancellationToken);
    }

    public ValueTask LeaveSharedNodeAsync(NodeUid nodeUid, CancellationToken cancellationToken)
    {
        return SharingOperations.LeaveSharedNodeAsync(this, nodeUid, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> TrashNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.TrashAsync(this, uids, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> DeleteNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.DeleteFromTrashAsync(this, uids, cancellationToken);
    }

    public IAsyncEnumerable<IdentifiedResult<NodeUid, Exception>> RestoreNodesAsync(IEnumerable<NodeUid> uids, CancellationToken cancellationToken)
    {
        return NodeOperations.RestoreFromTrashAsync(this, uids, cancellationToken);
    }

    public async IAsyncEnumerable<NodeUid> EnumerateTrashNodeUidsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var volumeId = await VolumeOperations.TryGetMainVolumeIdAsync(this, cancellationToken).ConfigureAwait(false);
        if (volumeId is null)
        {
            // Nothing to enumerate if the main volume doesn't exist
            yield break;
        }

        await foreach (var entry in VolumeOperations.EnumerateTrashAsync(this, volumeId.Value, cancellationToken).ConfigureAwait(false))
        {
            yield return entry;
        }
    }

    public async ValueTask EmptyTrashAsync(CancellationToken cancellationToken)
    {
        var volumeId = await VolumeOperations.TryGetMainVolumeIdAsync(this, cancellationToken).ConfigureAwait(false);

        if (volumeId is null)
        {
            return;
        }

        await VolumeOperations.EmptyTrashAsync(this, volumeId.Value, cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<DriveEvent> EnumerateEventsAsync(
        DriveEventScopeId eventScopeId,
        DriveEventId? cursorEventId,
        CancellationToken cancellationToken = default)
    {
        return VolumeOperations.EnumerateEventsAsync(this, eventScopeId.VolumeId, cursorEventId, cancellationToken);
    }

    /// <summary>
    /// Iterates through all devices for the user. The results are not sorted and the order is not guaranteed.
    /// </summary>
    /// <remarks>
    /// If a device's name cannot be decrypted, no error is thrown, but the device's name is set to an erroring result.
    /// </remarks>
    public IAsyncEnumerable<Device> EnumerateDevicesAsync(CancellationToken cancellationToken = default)
    {
        return DeviceOperations.EnumerateDevicesAsync(this, cancellationToken);
    }

    /// <summary>
    /// Registers a new device for the current user.
    /// </summary>
    public ValueTask<Device> CreateDeviceAsync(string name, DeviceType deviceType, CancellationToken cancellationToken)
    {
        return DeviceOperations.CreateDeviceAsync(this, name, deviceType, cancellationToken);
    }

    /// <summary>
    /// Renames an existing device.
    /// </summary>
    public ValueTask<Device> RenameDeviceAsync(DeviceUid deviceUid, string name, CancellationToken cancellationToken)
    {
        return DeviceOperations.RenameDeviceAsync(this, deviceUid, name, cancellationToken);
    }

    /// <summary>
    /// Permanently deletes a device from the user's account.
    /// </summary>
    public ValueTask DeleteDeviceAsync(DeviceUid deviceUid, CancellationToken cancellationToken)
    {
        return DeviceOperations.DeleteDeviceAsync(this, deviceUid, cancellationToken);
    }

    // A client without a second-level cache protects its secrets with a key that nothing keeps, so that no secrets are held unprotected.
    internal static DriveCache CreateCache(SecondLevelCacheConfiguration? configuration, int? maxMemoryEntryCountOverride = null)
    {
        var maxMemoryEntryCount = maxMemoryEntryCountOverride ?? DriveCache.DefaultMaxMemoryEntryCount;

        return configuration is null
            ? new DriveCache(null, DriveCryptography.CreateSecretsExporter(DriveCryptography.GenerateThrowAwaySecretsEncryptionKey()), maxMemoryEntryCount)
            : new DriveCache(configuration.Repository, DriveCryptography.CreateSecretsExporter(configuration.SecretsEncryptionKey), maxMemoryEntryCount);
    }

    private readonly record struct CreationParameters(
        IProtonAccountClient AccountClient,
        IDriveApiClients Api,
        IDriveCache Cache,
        IBlockVerifierFactory BlockVerifierFactory,
        IFeatureFlagProvider FeatureFlagProvider,
        ITelemetry Telemetry,
        HttpClient DefaultApiHttpClient,
        IDriveCryptography Cryptography,
#if PROTON_DRIVE_SEARCH
        Proton.Sdk.Storage.IBinaryKeyValueStore? SearchIndexStore = null,
#endif
        string? Uid = null,
        int? DegreeOfBlockTransferParallelism = null)
    {
        public static CreationParameters Create(
            IHttpClientFactory httpClientFactory,
            IProtonAccountClient accountClient,
            IFeatureFlagProvider featureFlagProvider,
            ITelemetry telemetry,
            ProtonDriveClientOptions? options = null)
        {
            var cache = CreateCache(options?.SecondLevelCache, options?.FirstLevelCacheMaxEntryCountOverride);

            var defaultHttpClient = new SdkHttpClientFactoryDecorator(httpClientFactory, options?.BindingsLanguage).CreateClientWithTimeout(
                options?.DefaultApiTimeoutSecondsOverride ?? ProtonApiDefaults.DefaultTimeoutSeconds);

            var storageHttpClient = new SdkHttpClientFactoryDecorator(httpClientFactory, options?.BindingsLanguage).CreateClientWithTimeout(
                options?.StorageApiTimeoutSecondsOverride ?? ProtonDriveDefaults.StorageApiTimeoutSeconds);

            var api = new DriveApiClients(defaultHttpClient, storageHttpClient);

            var cryptography = new DriveCryptography();

            return new CreationParameters(
                accountClient,
                api,
                cache,
                new BlockVerifierFactory(defaultHttpClient, cryptography),
                featureFlagProvider,
                telemetry,
                defaultHttpClient,
                cryptography,
#if PROTON_DRIVE_SEARCH
                options?.SearchIndexStore,
#endif
                options?.Uid,
                options?.DegreeOfBlockTransferParallelismOverride);
        }
    }
}
