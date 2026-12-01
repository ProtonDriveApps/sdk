import Foundation
import SwiftProtobuf

/// Handles photo upload operations for ProtonDrive
actor PhotoUploadsManager {

    typealias UploaderRequestSender = @Sendable (Proton_Drive_Sdk_DrivePhotosClientGetPhotoUploaderRequest) async throws -> ObjectHandle

    private let clientHandle: ObjectHandle
    private let logger: Logger?
    private let sendUploaderRequest: UploaderRequestSender
    private var activeUploads: [UUID: CancellationTokenSource] = [:]

    init(clientHandle: ObjectHandle, logger: Logger?, sendUploaderRequest: UploaderRequestSender? = nil) {
        self.clientHandle = clientHandle
        self.logger = logger
        self.sendUploaderRequest = sendUploaderRequest ?? { request in
            try await SDKRequestHandler.send(request, logger: logger)
        }
    }

    deinit {
        activeUploads.values.forEach {
            $0.free()
        }
    }

    func uploadPhotoOperation(
        name: String,
        fileURL: URL,
        fileSize: Int64,
        modificationTime: String,
        captureTime: Date,
        mainPhotoUid: SDKNodeUid?,
        mediaType: String,
        thumbnails: [ThumbnailData],
        tags: [Proton_Drive_Sdk_PhotoTag],
        additionalMetadata: [AdditionalMetadata],
        overrideExistingDraft: Bool,
        expectedSHA1: Data? = nil,
        cancellationToken: UUID,
        progressCallback: @escaping ProgressCallback
    ) async throws -> UploadOperation {
        let cancellationTokenSource = try await CancellationTokenSource(logger: logger)
        activeUploads[cancellationToken] = cancellationTokenSource

        let cancellationHandle = cancellationTokenSource.handle

        let uploaderHandle = try await buildUploader(
            name: name,
            fileSize: fileSize,
            modificationTime: modificationTime,
            mediaType: mediaType,
            captureTime: captureTime,
            mainPhotoUid: mainPhotoUid,
            tags: tags,
            additionalMetadata: additionalMetadata,
            overrideExistingDraft: overrideExistingDraft,
            cancellationHandle: cancellationHandle
        )

        let uploadOperation = try await uploadFromFile(
            fileUploaderHandle: uploaderHandle,
            fileURL: fileURL,
            progressCallback: progressCallback,
            cancellationToken: cancellationToken,
            cancellationHandle: cancellationHandle,
            thumbnails: thumbnails,
            expectedSHA1: expectedSHA1
        )
        return uploadOperation
    }

    private func uploadFromFile(
        fileUploaderHandle: ObjectHandle,
        fileURL: URL,
        progressCallback: @escaping ProgressCallback,
        cancellationToken: UUID,
        cancellationHandle: ObjectHandle,
        thumbnails: [ThumbnailData],
        expectedSHA1: Data? = nil
    ) async throws -> UploadOperation {
        let thumbnails = thumbnails.map {
            let count = $0.data.count
            let buffer = UnsafeMutablePointer<UInt8>.allocate(capacity: count)
            $0.data.copyBytes(to: buffer, count: count)
            return ($0.type, ObjectHandle(bitPattern: buffer), count)
        }
        let deallocateBuffers: @Sendable () -> Void = {
            thumbnails.forEach { _, handle, count in
                let pointer = UnsafeMutableRawPointer(bitPattern: handle)
                UnsafeMutableRawBufferPointer(start: pointer, count: count).deallocate()
            }
        }
        let uploaderRequest = Proton_Drive_Sdk_DrivePhotosClientUploadFromFileRequest.with {
            $0.uploaderHandle = Int64(fileUploaderHandle)
            $0.filePath = fileURL.path(percentEncoded: false)
            $0.progressAction = Int64(ObjectHandle(callback: cProgressCallbackForUpload))
            $0.cancellationTokenSourceHandle = Int64(cancellationHandle)
            if expectedSHA1 != nil {
                $0.sha1Function = Int64(ObjectHandle(callback: cExpectedSha1CallbackForUpload))
            }
            $0.thumbnails = thumbnails.map { type, handle, count in
                Proton_Drive_Sdk_Thumbnail.with {
                    $0.type = type == .thumbnail ? .thumbnail : .preview
                    $0.dataPointer = Int64(handle)
                    $0.dataLength = Int64(count)
                }
            }
        }

        let uploadOperationState = UploadOperationState(callback: progressCallback, expectedSHA1: expectedSHA1)
        let uploadControllerHandle: ObjectHandle = try await SDKRequestHandler.send(
            uploaderRequest,
            state: WeakReference(value: uploadOperationState),
            scope: .ownerManaged,
            owner: uploadOperationState,
            logger: logger
        )

        return UploadOperation(
            fileUploaderHandle: fileUploaderHandle,
            uploadControllerHandle: uploadControllerHandle,
            uploadOperationState: uploadOperationState,
            logger: logger,
            nodeType: .photo,
            onOperationCancel: { [weak self] in
                guard let self else { return }
                try await self.cancelUpload(with: cancellationToken)
            },
            onOperationDispose: { [weak self] in
                guard let self else { return }
                deallocateBuffers()
                await self.freeCancellationTokenSourceIfNeeded(cancellationToken: cancellationToken)
            }
        )
    }

    // API to cancel operation when the client does not use the UploadOperation
    func cancelUpload(with cancellationToken: UUID) async throws {
        guard let uploadCancellationToken = activeUploads[cancellationToken] else {
            throw ProtonDriveSDKError(interopError: .noCancellationTokenForIdentifier(operation: "upload"))
        }

        try await uploadCancellationToken.cancel()

        activeUploads[cancellationToken] = nil
        uploadCancellationToken.free()
    }

    private func freeCancellationTokenSourceIfNeeded(cancellationToken: UUID) {
        guard let cancellationTokenSource = activeUploads[cancellationToken] else { return }
        activeUploads[cancellationToken] = nil
        cancellationTokenSource.free()
    }

    /// Get a photo uploader for uploading files to Drive
    private func buildUploader(
        name: String,
        fileSize: Int64,
        modificationTime: String,
        mediaType: String,
        captureTime: Date,
        mainPhotoUid: SDKNodeUid?,
        tags: [Proton_Drive_Sdk_PhotoTag],
        additionalMetadata: [AdditionalMetadata],
        overrideExistingDraft: Bool,
        cancellationHandle: ObjectHandle
    ) async throws -> ObjectHandle {
        let uploaderRequest = Proton_Drive_Sdk_DrivePhotosClientGetPhotoUploaderRequest.with {
            $0.clientHandle = Int64(clientHandle)
            $0.name = name
            $0.mediaType = mediaType
            $0.size = fileSize

            $0.metadata = Proton_Drive_Sdk_PhotosFileUploadMetadata.with { metadata in
                metadata.lastModificationTime = modificationTime
                metadata.additionalMetadata = additionalMetadata.map { $0.toSDK }
                metadata.captureTime = Google_Protobuf_Timestamp(date: captureTime)
                if let mainPhotoUid {
                    metadata.mainPhotoUid = mainPhotoUid.sdkCompatibleIdentifier
                }
                metadata.tags = tags
            }
            $0.overrideExistingDraftByOtherClient = overrideExistingDraft
            $0.cancellationTokenSourceHandle = Int64(cancellationHandle)
        }

        let uploaderHandle = try await sendUploaderRequest(uploaderRequest)
        assert(uploaderHandle != 0)
        return uploaderHandle
    }
}
