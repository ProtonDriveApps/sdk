package me.proton.drive.sdk.internal

import me.proton.drive.sdk.entity.FileRevisionUploaderRequest
import me.proton.drive.sdk.entity.FileUploaderRequest
import me.proton.drive.sdk.entity.ThumbnailType
import me.proton.drive.sdk.extension.handleResponseCallback
import me.proton.drive.sdk.extension.toProtobuf
import proton.drive.sdk.ProtonDriveSdk
import proton.drive.sdk.ProtonDriveSdk.ThumbnailType.THUMBNAIL_TYPE_PREVIEW
import proton.drive.sdk.ProtonDriveSdk.ThumbnailType.THUMBNAIL_TYPE_THUMBNAIL
import proton.drive.sdk.fileUploaderFreeRequest
import proton.drive.sdk.request
import proton.drive.sdk.thumbnail
import proton.drive.sdk.uploadFromStreamRequest
import java.nio.ByteBuffer

class JniFileUploader internal constructor(owner: JniBaseProtonDriveSdk) : JniBaseProtonDriveSdk(owner) {

    suspend fun getFileUploader(
        clientHandle: Long,
        cancellationTokenSourceHandle: Long,
        request: FileUploaderRequest,
    ): Long = executeOnce("getFile", handleResponseCallback(::free, ::releaseAll)) {
        driveClientGetFileUploader =
            request.toProtobuf(clientHandle, cancellationTokenSourceHandle)
    }

    suspend fun getFileRevisionUploader(
        clientHandle: Long,
        cancellationTokenSourceHandle: Long,
        request: FileRevisionUploaderRequest,
    ): Long = executeOnce("getFileRevision", handleResponseCallback(::free, ::releaseAll)) {
        driveClientGetFileRevisionUploader =
            request.toProtobuf(clientHandle, cancellationTokenSourceHandle)
    }

    suspend fun uploadFromStream(
        uploaderHandle: Long,
        cancellationTokenSourceHandle: Long,
        thumbnails: Map<ThumbnailType, ByteArray>,
        onRead: (ByteBuffer) -> Int,
        onDispose: suspend () -> Unit,
        onProgress: suspend (ProtonDriveSdk.ProgressUpdate) -> Unit,
        sha1Provider: (() -> ByteArray)?,
        coroutineScopeProvider: CoroutineScopeProvider,
        controller: JniUploadController,
    ): Long = executeTransfer(
        name = "uploadFromStream",
        freeController = controller::free,
        releaseController = controller::releaseAll,
        clientBuilder = { response ->
            ProtonDriveSdkNativeClient(
                name = method("uploadFromStream"),
                response = response,
                read = onRead,
                dispose = onDispose,
                progress = onProgress,
                sha1Provider = sha1Provider ?: { error("sha1Provider not configured for uploadFromStream") },
                logger = internalLogger,
                coroutineScopeProvider = coroutineScopeProvider,
            )
        },
        requestBuilder = { nativeClient ->
            request {
                uploadFromStream = uploadFromStreamRequest {
                    this.uploaderHandle = uploaderHandle
                    this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                    readAction = ProtonDriveSdkNativeClient.getReadPointer()
                    progressAction = ProtonDriveSdkNativeClient.getProgressPointer()
                    cancelAction = JniJob.getCancelPointer()
                    disposeAction = ProtonDriveSdkNativeClient.getDisposePointer()
                    if (sha1Provider != null) {
                        sha1Function = ProtonDriveSdkNativeClient.getSha1Pointer()
                    }
                    thumbnails.forEach { (type, data) ->
                        this.thumbnails.add(thumbnail {
                            this.type = when (type) {
                                ThumbnailType.THUMBNAIL -> THUMBNAIL_TYPE_THUMBNAIL
                                ThumbnailType.PREVIEW -> THUMBNAIL_TYPE_PREVIEW
                            }
                            dataPointer = nativeClient.getByteArrayPointer(data)
                            dataLength = data.size.toLong()
                        })
                    }
                }
            }
        }
    )

    fun free(handle: Long) {
        dispatchAndRelease("free") {
            fileUploaderFree = fileUploaderFreeRequest { fileUploaderHandle = handle }
        }
    }
}
