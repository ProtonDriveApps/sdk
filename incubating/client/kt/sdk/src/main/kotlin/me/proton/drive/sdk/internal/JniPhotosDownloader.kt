package me.proton.drive.sdk.internal

import me.proton.drive.sdk.entity.PhotosDownloaderRequest
import me.proton.drive.sdk.extension.handleResponseCallback
import me.proton.drive.sdk.extension.toProtobuf
import proton.drive.sdk.ProtonDriveSdk
import proton.drive.sdk.drivePhotosClientDownloadToStreamRequest
import proton.drive.sdk.drivePhotosClientDownloaderFreeRequest
import proton.drive.sdk.request
import java.nio.ByteBuffer

class JniPhotosDownloader internal constructor(owner: JniBaseProtonDriveSdk) : JniBaseProtonDriveSdk(owner) {
    suspend fun getPhotoDownloader(
        clientHandle: Long,
        cancellationTokenSourceHandle: Long,
        request: PhotosDownloaderRequest,
    ): Long = executeOnce("create", handleResponseCallback(::free, ::releaseAll)) {
        drivePhotosClientGetPhotoDownloader = request.toProtobuf(clientHandle, cancellationTokenSourceHandle)
    }

    suspend fun downloadToStream(
        handle: Long,
        cancellationTokenSourceHandle: Long,
        onWrite: suspend (ByteBuffer) -> Unit,
        onDispose: suspend () -> Unit,
        onSeek: ((Long, Int) -> Long)? = null,
        onProgress: suspend (ProtonDriveSdk.ProgressUpdate) -> Unit,
        coroutineScopeProvider: CoroutineScopeProvider,
        controller: JniDownloadController,
    ): Long = executeTransfer(
        name = "downloadToStream",
        freeController = controller::free,
        releaseController = controller::releaseAll,
        clientBuilder = { response ->
            ProtonDriveSdkNativeClient(
                name = method("downloadToStream"),
                response = response,
                write = onWrite,
                // Converted explicitly: Kotlin 2.3.21 compiles the implicit conversion of a nullable
                // function to a nullable suspend function into bytecode that the JVM and D8 reject.
                seek = if (onSeek == null) null else { offset: Long, origin: Int -> onSeek(offset, origin) },
                dispose = onDispose,
                progress = onProgress,
                logger = internalLogger,
                coroutineScopeProvider = coroutineScopeProvider,
            )
        },
        requestBuilder = { client ->
            request {
                drivePhotosClientDownloadToStream = drivePhotosClientDownloadToStreamRequest {
                    this.downloaderHandle = handle
                    this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                    writeAction = ProtonDriveSdkNativeClient.getWritePointer()
                    progressAction = ProtonDriveSdkNativeClient.getProgressPointer()
                    cancelAction = JniJob.getCancelPointer()
                    disposeAction = ProtonDriveSdkNativeClient.getDisposePointer()
                    if (onSeek != null) {
                        seekAction = ProtonDriveSdkNativeClient.getSeekPointer()
                    }
                }
            }
        }
    )

    fun free(handle: Long) {
        dispatchAndRelease("free") {
            drivePhotosClientDownloaderFree = drivePhotosClientDownloaderFreeRequest {
                fileDownloaderHandle = handle
            }
        }
    }
}
