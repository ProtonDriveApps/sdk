import Foundation
import SwiftProtobuf

public actor ProtonPhotosClient: Sendable, ProtonSDKClient {

    private var clientHandle: ObjectHandle = 0
    nonisolated(unsafe) var sdkClientProvider: SDKClientProvider!
    private var downloadsManager: PhotoDownloadsManager!
    var uploadManager: PhotoUploadsManager!
    private var thumbnailsManager: DownloadThumbnailsManager!

    let accountClient: AccountClientProtocol
    let configuration: ProtonDriveClientConfiguration
    let httpClient: HttpClientProtocol
    let logger: ProtonDriveSDK.Logger
    let recordMetricEventCallback: RecordMetricEventCallback
    let featureFlagProviderCallback: FeatureFlagProviderCallback

    private enum OperationIdentifier: Hashable {
        case enumerateTimeline(UUID)
        case findPhotoDuplicates(UUID)
        case enumerateAlbumNodeUids(UUID)
        case enumerateAlbum(UUID)
        case getNode(UUID)
        case enumerateNodes(UUID)
        case leaveSharedNode(UUID)
        case reportRecentlyAccessed(UUID)
        case enumerateSharedWithMeNodeUids(UUID)
        case trashNode(UUID)
        case deleteNode(UUID)
        case restoreNode(UUID)
        case emptyTrash(UUID)
        case enumerateTrash(UUID)
        case enumerateEvents(UUID)
        case savePhotosToTimeline(UUID)
        case createAlbum(UUID)
        case updateAlbum(UUID)
        case deleteAlbum(UUID)
        case addPhotosToAlbum(UUID)
        case removePhotosFromAlbum(UUID)

        var operationName: String {
            switch self {
            case .enumerateTimeline: return "enumerateTimeline"
            case .findPhotoDuplicates: return "findPhotoDuplicates"
            case .enumerateAlbumNodeUids: return "enumerateAlbumNodeUids"
            case .enumerateAlbum: return "enumerateAlbum"
            case .getNode: return "getNode"
            case .enumerateNodes: return "enumerateNodes"
            case .leaveSharedNode: return "leaveSharedNode"
            case .reportRecentlyAccessed: return "reportRecentlyAccessed"
            case .enumerateSharedWithMeNodeUids: return "enumerateSharedWithMeNodeUids"
            case .trashNode: return "trashNode"
            case .deleteNode: return "deleteNode"
            case .restoreNode: return "restoreNode"
            case .emptyTrash: return "emptyTrash"
            case .enumerateTrash: return "enumerateTrash"
            case .enumerateEvents: return "enumerateEvents"
            case .savePhotosToTimeline: return "savePhotosToTimeline"
            case .createAlbum: return "createAlbum"
            case .updateAlbum: return "updateAlbum"
            case .deleteAlbum: return "deleteAlbum"
            case .addPhotosToAlbum: return "addPhotosToAlbum"
            case .removePhotosFromAlbum: return "removePhotosFromAlbum"
            }
        }
    }

    private var activeOperations: [OperationIdentifier: CancellationTokenSource] = [:]

    public init(
        configuration: ProtonDriveClientConfiguration,
        httpClient: HttpClientProtocol,
        accountClient: AccountClientProtocol,
        logCallback: @escaping LogCallback,
        featureFlagProviderCallback: @escaping FeatureFlagProviderCallback,
        recordMetricEventCallback: @escaping RecordMetricEventCallback
    ) async throws {
        self.accountClient = accountClient
        self.configuration = configuration
        self.httpClient = httpClient
        self.logger = try await Logger(logCallback: logCallback)

        self.recordMetricEventCallback = recordMetricEventCallback
        self.featureFlagProviderCallback = featureFlagProviderCallback

        let clientCreateRequest = Proton_Drive_Sdk_DrivePhotosClientCreateRequest.with {
            $0.baseURL = configuration.baseURL

            $0.httpClient = Proton_Drive_Sdk_HttpClient.with { httpClient in
                httpClient.requestFunction = Int64(ObjectHandle(callback: HttpClientRequestProcessor.cCompatibleHttpRequest))
                httpClient.responseContentReadAction = Int64(ObjectHandle(callback: HttpClientResponseProcessor.cCompatibleHttpResponseRead))
                httpClient.responseContentDisposeAction = Int64(ObjectHandle(callback: HttpClientResponseProcessor.cCompatibleHttpResponseDispose))
                httpClient.cancellationAction = Int64(ObjectHandle(callback: HttpClientRequestProcessor.cCompatibleHttpCancellationAction))
            }
            $0.accountRequestAction = Int64(ObjectHandle(callback: cCompatibleAccountClientRequest))

            if let secondLevelCache = configuration.secondLevelCache {
                $0.secondLevelCache = Proton_Drive_Sdk_SecondLevelCacheConfiguration.with {
                    $0.cachePath = secondLevelCache.cachePath
                    $0.secretsEncryptionKey = secondLevelCache.secretsEncryptionKey
                }
            }

            $0.telemetry = Proton_Drive_Sdk_Telemetry.with {
                $0.logAction = Int64(ObjectHandle(callback: cCompatibleLogCallback))
                $0.recordMetricAction = Int64(ObjectHandle(callback: cCompatibleTelemetryRecordMetricCallback))
            }

            $0.featureEnabledFunction = Int64(ObjectHandle(callback: cCompatibleFeatureFlagProviderCallback))

            $0.clientOptions = Proton_Drive_Sdk_ProtonDriveClientOptions(configuration: configuration)
        }

        // The registry retains the provider, which holds this client weakly. This client's
        // deinit removes all registrations keyed by that provider, including response buffers.
        // Registry tokens allow late callbacks to fail safely after that cleanup.
        self.sdkClientProvider = SDKClientProvider(client: self)
        let handle: Proton_Drive_Sdk_DrivePhotosClientCreateRequest.CallResultType = try await SDKRequestHandler
            .sendInteropRequest(
                clientCreateRequest,
                state: sdkClientProvider,
                scope: .ownerManaged,
                owner: sdkClientProvider,
                logger: logger
            )

        assert(handle != 0)
        self.clientHandle = ObjectHandle(handle)
        logger.trace("client handle: \(clientHandle)", category: "ProtonDriveClient")

        self.downloadsManager = PhotoDownloadsManager(clientHandle: clientHandle, logger: logger)
        self.uploadManager = PhotoUploadsManager(clientHandle: clientHandle, logger: logger)
        self.thumbnailsManager = DownloadThumbnailsManager(clientHandle: clientHandle, logger: logger)
    }

    deinit {
        CallbackHandleRegistry.shared.removeAll(ownedBy: sdkClientProvider)
        guard clientHandle != 0 else { return }
        Self.freeProtonPhotosClient(Int64(clientHandle), logger)
    }

    private static func freeProtonPhotosClient(_ clientHandle: Int64, _ logger: Logger?) {
        Task {
            let freeRequest = Proton_Drive_Sdk_DrivePhotosClientFreeRequest.with {
                $0.clientHandle = clientHandle
            }
            do {
                try await SDKRequestHandler.send(freeRequest, logger: logger) as Void
            } catch {
                // If the request to free the client failed, we have a memory leak, but not much else can be done.
                logger?.error(
                    "Proton_Drive_Sdk_DrivePhotosClientFreeRequest failed: \(error)",
                    category: "ProtonPhotosClient.freeProtonPhotosClient"
                )
            }
        }
    }

    private func cancelOperation(identifier: OperationIdentifier) async throws {
        guard let cancellationToken = activeOperations[identifier] else {
            throw ProtonDriveSDKError(interopError: .noCancellationTokenForIdentifier(operation: identifier.operationName))
        }

        try await cancellationToken.cancel()

        activeOperations[identifier] = nil
        cancellationToken.free()
    }

    private func createCancellationTokenSource(_ operationIdentifier: OperationIdentifier, _ logger: Logger) async throws -> CancellationTokenSource {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        activeOperations[operationIdentifier] = cancellationTokenSource
        return cancellationTokenSource
    }

    private func freeCancellationTokenSourceIfNeeded(identifier: OperationIdentifier) {
        guard let cancellationTokenSource = activeOperations[identifier] else { return }
        activeOperations[identifier] = nil
        cancellationTokenSource.free()
    }
}

extension ProtonPhotosClient {
    public func enumerateTimeline(
        in folderUid: SDKNodeUid,
        cancellationToken: UUID,
        onPhotoEnumerated: @escaping PhotoTimelineItemCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateTimeline(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateTimeline(cancellationToken))
        }

        let callbackState = TimelineItemEnumerationCallbackWrapper(callback: onPhotoEnumerated)

        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateTimelineRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cTimelineItemEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateTimeline(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateTimeline(cancellationToken))
    }
}

// MARK: - Duplicates

extension ProtonPhotosClient {
    /// Looks up the duplicates of local photos in the timeline, in batches.
    ///
    /// `matchTypes` chooses which kinds of existing photos count as duplicates, and a photo of any other kind is
    /// ignored. An unfinished upload is a `.timeline` match with `isUnfinishedUpload`. It is a duplicate by name alone
    /// and has the `clientUid` of the client that started it. An active, trashed or deleted photo is a duplicate when
    /// its content matches too.
    ///
    /// - Parameters:
    ///   - queries: The photos to look up, each with a caller-defined `queryId` that is unique within the call.
    ///   - matchTypes: The kinds of existing photos that count as duplicates. It cannot be empty.
    ///   - sha1Provider: Gives the SHA-1 of a photo content. Called at most once per photo, only when an existing
    ///     active, trashed or deleted photo with the same name remains to compare with.
    ///   - cancellationToken: Identifies the operation, to cancel it with `cancelFindPhotoDuplicates`.
    ///   - onResult: Receives one result per query as soon as it is known. A SHA-1 failure is reported
    ///     in the result of that photo only.
    public func findPhotoDuplicates(
        queries: [PhotoDuplicateQuery],
        matchTypes: Set<PhotoDuplicateMatchType>,
        sha1Provider: @escaping PhotoDuplicateSha1Provider,
        cancellationToken: UUID,
        onResult: @escaping PhotoDuplicateResultCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.findPhotoDuplicates(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .findPhotoDuplicates(cancellationToken))
        }

        let state = FindDuplicatesState(sha1Provider: sha1Provider, onResult: onResult)
        defer {
            state.cancelPendingSha1Requests()
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientFindDuplicatesRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.queries = queries.map { query in
                Proton_Drive_Sdk_PhotoDuplicateQuery.with {
                    $0.queryID = query.queryId
                    $0.name = query.name
                }
            }
            $0.matchTypes = matchTypes.map(\.sdkMatchType)
            $0.generateSha1Action = Int64(ObjectHandle(callback: cGenerateSha1CallbackForFindDuplicates))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cPhotoDuplicateResultCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: state),
            scope: .ownerManaged,
            owner: state,
            logger: logger
        )
    }

    public func cancelFindPhotoDuplicates(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .findPhotoDuplicates(cancellationToken))
    }
}

// MARK: - Albums
extension ProtonPhotosClient {
    /// Enumerates the UIDs of all albums.
    ///
    /// The results are not sorted and the order is not guaranteed.
    public func enumerateAlbumNodeUids(
        cancellationToken: UUID,
        onNodeUidEnumerated: @escaping NodeUidCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateAlbumNodeUids(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateAlbumNodeUids(cancellationToken))
        }

        let callbackState = NodeUidEnumerationCallbackWrapper(callback: onNodeUidEnumerated)

        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateAlbumNodeUidsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeUidEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateAlbumNodeUids(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateAlbumNodeUids(cancellationToken))
    }

    /// Enumerates the photos of an album, most recent first.
    public func enumerateAlbum(
        albumUid: SDKNodeUid,
        cancellationToken: UUID,
        onAlbumItemEnumerated: @escaping AlbumItemCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateAlbum(cancellationToken))
        }

        let callbackState = AlbumItemEnumerationCallbackWrapper(callback: onAlbumItemEnumerated)

        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.albumUid = albumUid.sdkCompatibleIdentifier
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cAlbumItemEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateAlbum(cancellationToken))
    }

    public func savePhotosToTimeline(
        photoUids: [SDKNodeUid],
        cancellationToken: UUID,
        onNodeResult: @escaping NodeResultCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.savePhotosToTimeline(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .savePhotosToTimeline(cancellationToken))
        }

        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let request = Proton_Drive_Sdk_DrivePhotosClientSavePhotosToTimelineRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.photoUids = photoUids.map(\.sdkCompatibleIdentifier)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }
        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelSavePhotosToTimeline(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .savePhotosToTimeline(cancellationToken))
    }

    /// Creates a new, empty album at the root of the photos volume.
    public func createAlbum(name: String, cancellationToken: UUID) async throws -> DriveNode {
        let cancellationTokenSource = try await createCancellationTokenSource(.createAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .createAlbum(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientCreateAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.name = name
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let sdkNode: Proton_Drive_Sdk_Node = try await SDKRequestHandler.send(request, logger: logger)
        return try DriveNode(sdkNode: sdkNode)
    }

    public func cancelCreateAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .createAlbum(cancellationToken))
    }

    /// Updates the album name and/or cover photo. A `nil` value leaves that field unchanged;
    /// with both `nil`, the album is returned as it is.
    public func updateAlbum(
        albumUid: SDKNodeUid,
        name: String? = nil,
        coverPhotoUid: SDKNodeUid? = nil,
        cancellationToken: UUID
    ) async throws -> DriveNode {
        let cancellationTokenSource = try await createCancellationTokenSource(.updateAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .updateAlbum(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientUpdateAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.albumUid = albumUid.sdkCompatibleIdentifier
            if let name {
                $0.name = name
            }
            if let coverPhotoUid {
                $0.coverPhotoUid = coverPhotoUid.sdkCompatibleIdentifier
            }
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let sdkNode: Proton_Drive_Sdk_Node = try await SDKRequestHandler.send(request, logger: logger)
        return try DriveNode(sdkNode: sdkNode)
    }

    public func cancelUpdateAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .updateAlbum(cancellationToken))
    }

    /// If the album also has photos that exist only in it, the call throws error code 200302 with
    /// `AlbumContainsPhotosNotInTimelineErrorData` unless `config` is `.force` (permanently delete them too)
    /// or `.saveToTimeline` (move them to the timeline first, then delete the album).
    public func deleteAlbum(
        albumUid: SDKNodeUid,
        config: AlbumDeletionConfig = .failIfContainsPhotosNotInTimeline,
        cancellationToken: UUID
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.deleteAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .deleteAlbum(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientDeleteAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.albumUid = albumUid.sdkCompatibleIdentifier
            $0.force = config == .force
            $0.saveToTimeline = config == .saveToTimeline
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(request, logger: logger)
    }

    public func cancelDeleteAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .deleteAlbum(cancellationToken))
    }

    /// Results are streamed per photo. A photo already in the album is reported as a per-node failure.
    public func addPhotosToAlbum(
        albumUid: SDKNodeUid,
        photoUids: [SDKNodeUid],
        cancellationToken: UUID,
        onNodeResult: @escaping NodeResultCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.addPhotosToAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .addPhotosToAlbum(cancellationToken))
        }

        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let request = Proton_Drive_Sdk_DrivePhotosClientAddPhotosToAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.albumUid = albumUid.sdkCompatibleIdentifier
            $0.photoUids = photoUids.map(\.sdkCompatibleIdentifier)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }
        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelAddPhotosToAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .addPhotosToAlbum(cancellationToken))
    }

    /// Results are streamed per photo.
    public func removePhotosFromAlbum(
        albumUid: SDKNodeUid,
        photoUids: [SDKNodeUid],
        cancellationToken: UUID,
        onNodeResult: @escaping NodeResultCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.removePhotosFromAlbum(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .removePhotosFromAlbum(cancellationToken))
        }

        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let request = Proton_Drive_Sdk_DrivePhotosClientRemovePhotosFromAlbumRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.albumUid = albumUid.sdkCompatibleIdentifier
            $0.photoUids = photoUids.map(\.sdkCompatibleIdentifier)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }
        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelRemovePhotosFromAlbum(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .removePhotosFromAlbum(cancellationToken))
    }
}

// MARK: - Nodes
extension ProtonPhotosClient {
    /// Fetches a single node (photo, album, or folder) by its UID.
    ///
    /// Album nodes are returned as `DriveNode.album` carrying the album metadata.
    /// Returns `nil` when no node exists for the UID.
    public func getNode(nodeUid: SDKNodeUid, cancellationToken: UUID) async throws -> DriveNode? {
        let cancellationTokenSource = try await createCancellationTokenSource(.getNode(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .getNode(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientGetNodeRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUid = nodeUid.sdkCompatibleIdentifier
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let sdkNode: Proton_Drive_Sdk_Node? = try await SDKRequestHandler.send(request, logger: logger)
        guard let sdkNode else { return nil }
        return try DriveNode(sdkNode: sdkNode)
    }

    public func cancelGetNode(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .getNode(cancellationToken))
    }

    /// Calls `onNodeEnumerated` once per requested UID, in no guaranteed order.
    /// A node that does not exist or is not accessible to the user is a `failure` whose error's `additionalErrorData` is a
    /// `NodeNotFoundErrorData`: check the error itself, not its `innerError`, and not only its code, which other API errors can carry too.
    /// Any other failure of a node means that the node may still exist, so do not treat it as deleted.
    /// The failure of one node does not stop the enumeration; a failure of the whole request ends it and throws.
    public func enumerateNodes(
        nodeUids: [SDKNodeUid],
        cancellationToken: UUID,
        onNodeEnumerated: @escaping NodeCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateNodes(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateNodes(cancellationToken))
        }

        let callbackState = NodeEnumerationCallbackWrapper(callback: onNodeEnumerated)
        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateNodesRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUids = nodeUids.map(\.sdkCompatibleIdentifier)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateNodes(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateNodes(cancellationToken))
    }
}

// MARK: - Download
extension ProtonPhotosClient {
    /// Calls `onThumbnailDownloaded` once per distinct revision UID, in no guaranteed order.
    /// A `success` holds the decrypted thumbnail data and a `failure` holds the error that prevented it.
    /// A revision with no thumbnail available is a `failure` whose error's `additionalErrorData` is a `ThumbnailNotFoundErrorData`:
    /// check the error itself, not its `innerError`, and not only its code, which other API errors can carry too.
    /// The failure of one revision does not stop the enumeration; a failure of the whole request ends it and throws.
    public func downloadThumbnails(
        revisionUids: [SDKRevisionUid],
        type: ThumbnailData.ThumbnailType,
        cancellationToken: UUID,
        onThumbnailDownloaded: @escaping ThumbnailCallback
    ) async throws {
        try await thumbnailsManager.downloadPhotoThumbnails(
            revisionUids: revisionUids,
            type: type,
            cancellationToken: cancellationToken,
            onThumbnailDownloaded: onThumbnailDownloaded
        )
    }

    /// Convenience API for when you don't need a more granular control over the download (pause, resume etc.)
    public func download(
        photoUid: SDKNodeUid,
        destinationUrl: URL,
        cancellationToken: UUID,
        progressCallback: @escaping ProgressCallback,
        onRetriableErrorReceived: @Sendable @escaping (Error) -> Void
    ) async throws -> VerificationIssue? {
        let operation = try await downloadOperation(
            photoUid: photoUid,
            destinationUrl: destinationUrl,
            cancellationToken: cancellationToken,
            progressCallback: progressCallback
        )
        return try await operation.awaitDownloadWithResilience(
            operationalResilience: configuration.downloadOperationalResilience,
            onRetriableErrorReceived: onRetriableErrorReceived
        )
    }

    public func cancelPhotoDownload(cancellationToken: UUID) async throws {
        try await downloadsManager.cancelDownload(with: cancellationToken)
    }

    /// Cancels the `downloadThumbnails` call started on this client with the same `cancellationToken`.
    /// - Throws: `noCancellationTokenForIdentifier` when that call is not running, for example because it already finished.
    public func cancelPhotoThumbnailsDownload(cancellationToken: UUID) async throws {
        try await thumbnailsManager.cancelDownload(with: cancellationToken)
    }

    public func downloadOperation(
        photoUid: SDKNodeUid,
        destinationUrl: URL,
        cancellationToken: UUID,
        progressCallback: @escaping ProgressCallback
    ) async throws -> DownloadOperation {
        try await downloadsManager.downloadPhotoOperation(
            photoUid: photoUid,
            destinationUrl: destinationUrl,
            cancellationToken: cancellationToken,
            progressCallback: progressCallback
        )
    }

    /// Opens a seekable, read-only view of the photo's content that downloads only the blocks that are read.
    /// Cancelling the calling task cancels the opening.
    /// - Throws: `ProtonDriveSDKError` whose `type` is `SeekingNotSupportedException` when the photo cannot be
    ///   read in parts; download the whole photo instead, or whose `type` is `ArgumentOutOfRangeException` when
    ///   `cachedBlockCount` is outside 1 to `SeekableContent.maxCachedBlockCount`.
    /// - Parameter cachedBlockCount: How many decrypted blocks to keep. A player that reads from several places of a file at
    ///   once, such as a movie with subtitles stored apart from its frames, can keep more so that it does not download them again.
    public func seekableContent(
        photoUid: SDKNodeUid,
        cachedBlockCount: Int = SeekableContent.defaultCachedBlockCount
    ) async throws -> SeekableContent {
        try await downloadsManager.seekableContent(photoUid: photoUid, cachedBlockCount: cachedBlockCount)
    }
}

// MARK: - Upload
extension ProtonPhotosClient {
    /// - Parameters:
    ///   - modificationTime: ISO 8601 date and time with UTC offset, e.g. `2026-10-21T09:55:00+08:00`.
    ///     Seconds and the offset (`Z` or `±hh:mm`) are required; any other format makes the call throw.
    ///   - overrideExistingDraft: When another client has an unfinished upload with the same name, which may still be running, the upload
    ///     fails with a name-conflict error whose `NodeNameConflictErrorData.isFileDraft` is `true`. `true` deletes that unfinished upload;
    ///     pass it only after the user chose to replace it rather than upload under another name.
    public func uploadPhoto(
        name: String,
        fileURL: URL,
        fileSize: Int64,
        modificationTime: String,
        captureTime: Date,
        mainPhotoUid: SDKNodeUid?,
        mediaType: String,
        thumbnails: [ThumbnailData],
        tags: [Int],
        additionalMetadata: [AdditionalMetadata],
        overrideExistingDraft: Bool = false,
        expectedSHA1: Data? = nil,
        cancellationToken: UUID,
        progressCallback: @escaping ProgressCallback,
        onRetriableErrorReceived: @Sendable @escaping (Error) -> Void
    ) async throws -> UploadedFileIdentifiers {
        let operation = try await uploadOperation(
            name: name,
            fileURL: fileURL,
            fileSize: fileSize,
            modificationTime: modificationTime,
            captureTime: captureTime,
            mainPhotoUid: mainPhotoUid,
            mediaType: mediaType,
            thumbnails: thumbnails,
            tags: tags,
            additionalMetadata: additionalMetadata,
            overrideExistingDraft: overrideExistingDraft,
            expectedSHA1: expectedSHA1,
            cancellationToken: cancellationToken,
            progressCallback: progressCallback
        )

        return try await startUpload(
            operation: operation,
            onRetriableErrorReceived: onRetriableErrorReceived
        )
    }

    public func startUpload(
        operation: UploadOperation,
        onRetriableErrorReceived: @Sendable @escaping (Error) -> Void
    ) async throws -> UploadedFileIdentifiers {
        if try await operation.isPaused() {
            try await operation.resume()
        }
        return try await operation.awaitUploadWithResilience(
            operationalResilience: configuration.uploadOperationalResilience,
            onRetriableErrorReceived: onRetriableErrorReceived
        )
    }

    /// - Parameters:
    ///   - modificationTime: ISO 8601 date and time with UTC offset, e.g. `2026-10-21T09:55:00+08:00`.
    ///     Seconds and the offset (`Z` or `±hh:mm`) are required; any other format makes the call throw.
    ///   - overrideExistingDraft: When another client has an unfinished upload with the same name, which may still be running, the upload
    ///     fails with a name-conflict error whose `NodeNameConflictErrorData.isFileDraft` is `true`. `true` deletes that unfinished upload;
    ///     pass it only after the user chose to replace it rather than upload under another name.
    public func uploadOperation(
        name: String,
        fileURL: URL,
        fileSize: Int64,
        modificationTime: String,
        captureTime: Date,
        mainPhotoUid: SDKNodeUid?,
        mediaType: String,
        thumbnails: [ThumbnailData],
        tags: [Int],
        additionalMetadata: [AdditionalMetadata],
        overrideExistingDraft: Bool = false,
        expectedSHA1: Data? = nil,
        cancellationToken: UUID,
        progressCallback: @escaping ProgressCallback
    ) async throws -> UploadOperation {
        let mappedTags = tags.compactMap { Proton_Drive_Sdk_PhotoTag(rawValue: $0) }
        guard mappedTags.count == tags.count else {
            let inputTags = Set(tags)
            let knownTags = Set(mappedTags.map(\.rawValue))
            let unknownTags = Array(inputTags.subtracting(knownTags))
            throw ProtonDriveSDKError(interopError: .containsUnknownPhotoTags(tags: unknownTags))
        }

        return try await uploadManager.uploadPhotoOperation(
            name: name,
            fileURL: fileURL,
            fileSize: fileSize,
            modificationTime: modificationTime,
            captureTime: captureTime,
            mainPhotoUid: mainPhotoUid,
            mediaType: mediaType,
            thumbnails: thumbnails,
            tags: mappedTags,
            additionalMetadata: additionalMetadata,
            overrideExistingDraft: overrideExistingDraft,
            expectedSHA1: expectedSHA1,
            cancellationToken: cancellationToken,
            progressCallback: progressCallback
        )
    }

    public func cancelUpload(with token: UUID) async throws {
        try await uploadManager.cancelUpload(with: token)
    }
}

// MARK: - Sharing
extension ProtonPhotosClient {

    public func leaveSharedNode(nodeUid: SDKNodeUid, cancellationToken: UUID) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.leaveSharedNode(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .leaveSharedNode(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientLeaveSharedNodeRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUid = nodeUid.sdkCompatibleIdentifier
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(request, logger: logger)
    }

    public func cancelLeaveSharedNode(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .leaveSharedNode(cancellationToken))
    }

    public func reportRecentlyAccessed(
        items: [RecentlyAccessedReportItem],
        cancellationToken: UUID
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.reportRecentlyAccessed(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .reportRecentlyAccessed(cancellationToken))
        }

        let request = Proton_Drive_Sdk_DrivePhotosClientReportRecentlyAccessedRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.items = items.map { item in
                Proton_Drive_Sdk_RecentlyAccessedReportItem.with {
                    $0.nodeUid = item.nodeUid.sdkCompatibleIdentifier
                    if let accessTime = item.accessTime {
                        $0.accessTime = Google_Protobuf_Timestamp(date: accessTime)
                    }
                }
            }
        }

        let _: Void = try await SDKRequestHandler.send(request, logger: logger)
    }

    public func cancelReportRecentlyAccessed(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .reportRecentlyAccessed(cancellationToken))
    }

    /// Enumerates the UIDs of all photo nodes that the current user has shared by them.
    ///
    /// The results are not sorted and the order is not guaranteed.
    public func enumerateSharedNodeUids(onNodeUidEnumerated: @escaping NodeUidCallback) async throws {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        defer {
            cancellationTokenSource.free()
        }

        let callbackState = NodeUidEnumerationCallbackWrapper(callback: onNodeUidEnumerated)
        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateSharedNodeUidsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeUidEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    /// Enumerates the UIDs of all photo nodes (including shared albums) that have been shared with the current user.
    ///
    /// The results are not sorted and the order is not guaranteed.
    public func enumerateSharedWithMeNodeUids(
        cancellationToken: UUID,
        onNodeUidEnumerated: @escaping NodeUidCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateSharedWithMeNodeUids(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateSharedWithMeNodeUids(cancellationToken))
        }

        let callbackState = NodeUidEnumerationCallbackWrapper(callback: onNodeUidEnumerated)
        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateSharedWithMeNodeUidsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeUidEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateSharedWithMeNodeUids(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateSharedWithMeNodeUids(cancellationToken))
    }
}

// MARK: - Tags

extension ProtonPhotosClient {
    /// Adds and/or removes tags on the given photos, streaming a per-photo result as each update completes.
    public func updatePhotos(_ updates: [PhotoTagsUpdate], onNodeResult: @escaping NodeResultCallback) async throws {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        defer {
            cancellationTokenSource.free()
        }

        let sdkUpdates: [Proton_Drive_Sdk_PhotoTagsUpdate] = try updates.map { update in
            var proto = Proton_Drive_Sdk_PhotoTagsUpdate()
            proto.nodeUid = update.nodeUid.sdkCompatibleIdentifier
            proto.tagsToAdd = try Self.mapPhotoTags(update.tagsToAdd)
            proto.tagsToRemove = try Self.mapPhotoTags(update.tagsToRemove)
            return proto
        }

        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let request = Proton_Drive_Sdk_DrivePhotosClientUpdatePhotosRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.updates = sdkUpdates
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    private static func mapPhotoTags(_ tags: [PhotoTag]) throws -> [Proton_Drive_Sdk_PhotoTag] {
        let mappedTags = tags.compactMap { Proton_Drive_Sdk_PhotoTag(rawValue: $0.rawValue) }
        guard mappedTags.count == tags.count else {
            let unknownTags = Array(Set(tags.map(\.rawValue)).subtracting(Set(mappedTags.map(\.rawValue))))
            throw ProtonDriveSDKError(interopError: .containsUnknownPhotoTags(tags: unknownTags))
        }
        return mappedTags
    }
}

// MARK: Trash operations
extension ProtonPhotosClient {
    public func trash(nodes: [SDKNodeUid], cancellationToken: UUID, onNodeResult: @escaping NodeResultCallback) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.trashNode(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .trashNode(cancellationToken))
        }
        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let trashRequest = Proton_Drive_Sdk_DrivePhotosClientTrashNodesRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUids = nodes.map(\.sdkCompatibleIdentifier)
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
        }
        let _: Void = try await SDKRequestHandler.send(
            trashRequest,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelTrash(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .trashNode(cancellationToken))
    }

    public func delete(nodes: [SDKNodeUid], cancellationToken: UUID, onNodeResult: @escaping NodeResultCallback) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.deleteNode(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .deleteNode(cancellationToken))
        }
        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let deleteRequest = Proton_Drive_Sdk_DrivePhotosClientDeleteNodesRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUids = nodes.map { $0.sdkCompatibleIdentifier }
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            deleteRequest,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelDelete(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .deleteNode(cancellationToken))
    }

    public func restore(nodes: [SDKNodeUid], cancellationToken: UUID, onNodeResult: @escaping NodeResultCallback) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.restoreNode(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .restoreNode(cancellationToken))
        }

        let callbackState = NodeResultEnumerationCallbackWrapper(callback: onNodeResult)
        let restoreRequest = Proton_Drive_Sdk_DrivePhotosClientRestoreNodesRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.nodeUids = nodes.map { $0.sdkCompatibleIdentifier }
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeResultEnumerationCallback))
        }

        let _: Void = try await SDKRequestHandler.send(
            restoreRequest,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelRestore(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .restoreNode(cancellationToken))
    }

    public func emptyTrash(cancellationToken: UUID) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.emptyTrash(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .emptyTrash(cancellationToken))
        }

        let emptyTrashRequest = Proton_Drive_Sdk_DrivePhotosClientEmptyTrashRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(emptyTrashRequest, logger: logger)
    }

    public func cancelEmptyTrash(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .emptyTrash(cancellationToken))
    }

    public func enumerateTrashNodeUids(
        cancellationToken: UUID,
        onNodeUidEnumerated: @escaping NodeUidCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateTrash(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateTrash(cancellationToken))
        }

        let callbackState = NodeUidEnumerationCallbackWrapper(callback: onNodeUidEnumerated)
        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateTrashRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.yieldAction = Int64(ObjectHandle(callback: cNodeUidEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateTrash(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateTrash(cancellationToken))
    }

    public func enumerateEvents(
        treeEventScopeId: String,
        cursor: String?,
        cancellationToken: UUID,
        onDriveEventEnumerated: @escaping DriveEventCallback
    ) async throws {
        let cancellationTokenSource = try await createCancellationTokenSource(.enumerateEvents(cancellationToken), logger)
        defer {
            freeCancellationTokenSourceIfNeeded(identifier: .enumerateEvents(cancellationToken))
        }

        let callbackState = DriveEventEnumerationCallbackWrapper(callback: onDriveEventEnumerated)
        let request = Proton_Drive_Sdk_DrivePhotosClientEnumerateEventsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.treeEventScopeID = treeEventScopeId
            if let cursor {
                $0.cursorEventID = cursor
            }
            $0.yieldAction = Int64(ObjectHandle(callback: cDriveEventEnumerationCallback))
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
        }

        let _: Void = try await SDKRequestHandler.send(
            request,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    public func cancelEnumerateEvents(cancellationToken: UUID) async throws {
        try await cancelOperation(identifier: .enumerateEvents(cancellationToken))
    }
}
