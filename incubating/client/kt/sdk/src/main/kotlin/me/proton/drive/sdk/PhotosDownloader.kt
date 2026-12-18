package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineScope
import me.proton.drive.sdk.LoggerProvider.Level.DEBUG
import me.proton.drive.sdk.LoggerProvider.Level.INFO
import me.proton.drive.sdk.extension.seek
import me.proton.drive.sdk.extension.toEntity
import me.proton.drive.sdk.extension.toPercentageString
import me.proton.drive.sdk.internal.JniDownloadController
import me.proton.drive.sdk.internal.JniPhotosDownloader
import me.proton.drive.sdk.internal.JniSeekableStream
import me.proton.drive.sdk.internal.ownedCancellationTokenSource
import me.proton.drive.sdk.internal.toLogId
import java.nio.channels.SeekableByteChannel
import java.nio.channels.WritableByteChannel
import java.util.concurrent.atomic.AtomicReference

class PhotosDownloader internal constructor(
    client: SdkNode,
    internal val handle: Long,
    private val bridge: JniPhotosDownloader,
    override val cancellationTokenSource: CancellationTokenSource
) : SdkNode(client), SeekableDownloader {

    override suspend fun downloadToStream(
        coroutineScope: CoroutineScope,
        channel: WritableByteChannel,
    ): DownloadController = ownedCancellationTokenSource { source ->
        log(INFO, "downloadToStream")
        val coroutineScopeReference = AtomicReference(coroutineScope)
        val controllerReference = AtomicReference<CommonDownloadController>()
        // Holds this downloader from before the transfer starts, so a close in between waits for the transfer.
        val controllerBridge = JniDownloadController(owner = bridge)
        val handle = bridge.downloadToStream(
            handle = handle,
            cancellationTokenSourceHandle = source.handle,
            onWrite = channel::write,
            onDispose = channel::close,
            onSeek = if (channel is SeekableByteChannel) {
                channel::seek
            } else {
                null
            },
            onProgress = { progressUpdate ->
                with(progressUpdate) {
                    bridge.internalLogger(DEBUG, "progress: ${progressUpdate.toPercentageString()}")
                    controllerReference.get()?.emitProgress(toEntity())
                }
            },
            coroutineScopeProvider = coroutineScopeReference::get,
            controller = controllerBridge,
        )
        CommonDownloadController(
            downloader = this@PhotosDownloader,
            handle = handle,
            bridge = controllerBridge,
            coroutineScopeConsumer = coroutineScopeReference::set,
            cancellationTokenSource = source,
        ).also(controllerReference::set)
    }

    override suspend fun seekableContent(cachedBlockCount: Int): SeekableContent {
        requireCachedBlockCount(cachedBlockCount)
        val streamBridge = JniSeekableStream(owner = bridge)
        return openSeekableContent(this, streamBridge) { sourceHandle ->
            log(INFO, "seekableContent")
            streamBridge.getFromPhotosDownloader(handle, sourceHandle, cachedBlockCount)
        }
    }

    override fun close() {
        log(DEBUG, "close")
        bridge.free(handle)
        cancellationTokenSource.close()
        super.close()
    }

    override suspend fun cancel() {
        log(INFO, "cancel")
        super.cancel()
    }

    private fun log(level: LoggerProvider.Level, message: String) {
        bridge.clientLogger(level, "PhotosDownloader(${handle.toLogId()}) $message")
    }
}

