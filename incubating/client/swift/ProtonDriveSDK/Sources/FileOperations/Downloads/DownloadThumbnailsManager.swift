import Foundation

/// Handles file download operations for ProtonDrive
actor DownloadThumbnailsManager {

    private let clientHandle: ObjectHandle
    private let logger: Logger?
    private var activeDownloads: [UUID: CancellationTokenSource] = [:]

    init(clientHandle: ObjectHandle, logger: Logger?) {
        self.clientHandle = clientHandle
        self.logger = logger
    }

    deinit {
        activeDownloads.values.forEach {
            $0.free()
        }
    }

    /// Download thumbnails for revision UIDs
    func downloadThumbnails(
        revisionUids: [SDKRevisionUid],
        type: ThumbnailData.ThumbnailType,
        cancellationToken: UUID,
        onThumbnailDownloaded: @escaping ThumbnailCallback
    ) async throws {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        activeDownloads[cancellationToken] = cancellationTokenSource

        defer {
            if let cancellationTokenSource = activeDownloads[cancellationToken] {
                activeDownloads[cancellationToken] = nil
                cancellationTokenSource.free()
            }
        }

        let thumbnailsRequest = Proton_Drive_Sdk_DriveClientEnumerateThumbnailsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.revisionUids = revisionUids.map(\.sdkCompatibleIdentifier)
            $0.type = type.sdkType
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cThumbnailEnumerationCallback))
        }

        let callbackState = ThumbnailEnumerationCallbackWrapper(callback: onThumbnailDownloaded)

        let _: Void = try await SDKRequestHandler.send(
            thumbnailsRequest,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    func downloadPhotoThumbnails(
        revisionUids: [SDKRevisionUid],
        type: ThumbnailData.ThumbnailType,
        cancellationToken: UUID,
        onThumbnailDownloaded: @escaping ThumbnailCallback
    ) async throws {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        activeDownloads[cancellationToken] = cancellationTokenSource

        defer {
            if let cancellationTokenSource = activeDownloads[cancellationToken] {
                activeDownloads[cancellationToken] = nil
                cancellationTokenSource.free()
            }
        }

        let thumbnailsRequest = Proton_Drive_Sdk_DrivePhotosClientEnumerateThumbnailsRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.revisionUids = revisionUids.map(\.sdkCompatibleIdentifier)
            $0.type = type.sdkType
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSource.handle)
            $0.yieldAction = Int64(ObjectHandle(callback: cThumbnailEnumerationCallback))
        }

        let callbackState = ThumbnailEnumerationCallbackWrapper(callback: onThumbnailDownloaded)

        let _: Void = try await SDKRequestHandler.send(
            thumbnailsRequest,
            state: WeakReference(value: callbackState),
            scope: .ownerManaged,
            owner: callbackState,
            logger: logger
        )
    }

    func cancelDownload(with cancellationToken: UUID) async throws {
        // Removed before the await: the actor is reentrant, and the download's `defer` must not free it too.
        guard let downloadCancellationToken = activeDownloads.removeValue(forKey: cancellationToken) else {
            throw ProtonDriveSDKError(interopError: .noCancellationTokenForIdentifier(operation: "thumbnails download"))
        }
        defer { downloadCancellationToken.free() }

        try await downloadCancellationToken.cancel()
    }
}

private extension ThumbnailData.ThumbnailType {
    var sdkType: Proton_Drive_Sdk_ThumbnailType {
        switch self {
        case .preview:
            return .preview
        case .thumbnail:
            return .thumbnail
        }
    }
}
