package me.proton.drive.sdk

import java.nio.ByteBuffer

/**
 * A read-only, seekable view of a file's content, for playing a video or reading part of a file without
 * downloading all of it.
 *
 * Only the blocks that are read are downloaded, nothing is read ahead, and the last decrypted blocks are kept
 * (2 unless the app asked for more when opening), so reading on within a block does not download it again.
 * The authenticity of the content is not checked: blocks are only decrypted, and neither their signatures nor
 * the file's signed manifest are verified. Use [Downloader.downloadToStream] for verified content.
 *
 * Calls are serialized: a seek during a read waits for it, and the read returns data from its starting
 * position. Close the content before its downloader and the downloader before its client. Closing is
 * idempotent and returns immediately, requesting cancellation of any read in progress. After cancellation by
 * [close] or by the calling coroutine, [read] waits for native access to the buffer to finish.
 * A read that fails or is cancelled leaves the content position unchanged, so reading again retries from
 * the same place.
 */
interface SeekableContent : AutoCloseable {

    /**
     * The length of the file's decrypted content in bytes.
     * @throws IllegalStateException once this content is closed, even if the length is cached.
     * @throws ProtonDriveSdkException if the SDK cannot retrieve the length.
     */
    suspend fun length(): Long

    /**
     * Moves to [position], counted from the start of the content. Positions past the end are allowed;
     * reading there returns nothing.
     * @throws IllegalArgumentException if [position] is negative.
     * @throws IllegalStateException once this content is closed.
     * @throws ProtonDriveSdkException if the SDK cannot seek to the requested position.
     */
    suspend fun seek(position: Long)

    /**
     * Reads into the writable direct [buffer] from its current position up to its limit. A successful read
     * advances both the buffer position and the content position by the number of bytes read. A read can
     * return fewer bytes than requested at a block boundary.
     * Keep the buffer valid and available exclusively to this call until it returns or throws.
     * On failure or cancellation, the buffer position stays the same. Bytes in the requested range may have changed.
     *
     * @return The number of bytes read, `-1` at the end of the content, or `0` if the buffer has no remaining space.
     * @throws IllegalArgumentException if the buffer is non-direct or read-only.
     * @throws IllegalStateException once this content is closed.
     * @throws ProtonDriveSdkException with `error.type` equal to `SeekingNotSupportedException` when a block is
     * unavailable or does not have the expected size, also in the middle of playback; download the whole file
     * instead.
     */
    suspend fun read(buffer: ByteBuffer): Int

    companion object {
        /** How many decrypted blocks are kept when the app does not ask for another number. */
        const val DEFAULT_CACHED_BLOCK_COUNT = 2

        /** The most decrypted blocks an app can ask to keep. Each block usually takes 4 MiB of memory. */
        const val MAX_CACHED_BLOCK_COUNT = 16
    }
}
