package me.proton.drive.sdk.internal

import me.proton.drive.sdk.extension.IntResponseCallback
import me.proton.drive.sdk.extension.LongResponseCallback
import proton.drive.sdk.ProtonDriveSdk.StreamSeekOrigin
import proton.drive.sdk.drivePhotosClientGetSeekableStreamRequest
import proton.drive.sdk.fileDownloaderGetSeekableStreamRequest
import proton.drive.sdk.seekableStreamFreeRequest
import proton.drive.sdk.seekableStreamGetLengthRequest
import proton.drive.sdk.seekableStreamReadRequest
import proton.drive.sdk.seekableStreamSeekRequest
import java.lang.ref.Reference
import java.nio.ByteBuffer

internal class JniSeekableStream(
    private val owner: JniBaseProtonDriveSdk,
) : JniBaseProtonDriveSdk(owner), SeekableStreamBridge {

    // The hold protects callbacks, not the downloader handle. Queue both opens with the downloader's free.
    suspend fun getFromFileDownloader(
        downloaderHandle: Long,
        cancellationTokenSourceHandle: Long,
        cachedBlockCount: Int,
    ): Long =
        owner.executeOnce("getFromFileDownloader", LongResponseCallback) {
            fileDownloaderGetSeekableStream = fileDownloaderGetSeekableStreamRequest {
                this.downloaderHandle = downloaderHandle
                this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                this.cachedBlockCount = cachedBlockCount
            }
        }

    suspend fun getFromPhotosDownloader(
        downloaderHandle: Long,
        cancellationTokenSourceHandle: Long,
        cachedBlockCount: Int,
    ): Long =
        owner.executeOnce("getFromPhotosDownloader", LongResponseCallback) {
            drivePhotosClientGetSeekableStream = drivePhotosClientGetSeekableStreamRequest {
                this.downloaderHandle = downloaderHandle
                this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                this.cachedBlockCount = cachedBlockCount
            }
        }

    override suspend fun length(handle: Long): Long = executeOnce("length", LongResponseCallback) {
        seekableStreamGetLength = seekableStreamGetLengthRequest { streamHandle = handle }
    }

    override suspend fun seek(handle: Long, position: Long): Long = executeOnce("seek", LongResponseCallback) {
        seekableStreamSeek = seekableStreamSeekRequest {
            streamHandle = handle
            offset = position
            origin = StreamSeekOrigin.STREAM_SEEK_ORIGIN_BEGIN
        }
    }

    override suspend fun read(
        handle: Long,
        buffer: ByteBuffer,
        cancellationTokenSourceHandle: Long
    ): Int {
        val pointer = JniBuffer.getBufferPointer(buffer)
        require(pointer != 0L) { "The buffer must have a native address" }
        val offset = buffer.position()
        val length = buffer.remaining()
        try {
            return executeOnce("read", IntResponseCallback) {
                seekableStreamRead = seekableStreamReadRequest {
                    streamHandle = handle
                    bufferPointer = pointer + offset
                    bufferLength = length
                    this.cancellationTokenSourceHandle = cancellationTokenSourceHandle
                }
            }
        } finally {
            Reference.reachabilityFence(buffer)
        }
    }

    override fun releaseWithoutHandle() = releaseAll()

    override fun free(handle: Long) {
        dispatchAndRelease("free") {
            seekableStreamFree = seekableStreamFreeRequest { streamHandle = handle }
        }
    }
}
