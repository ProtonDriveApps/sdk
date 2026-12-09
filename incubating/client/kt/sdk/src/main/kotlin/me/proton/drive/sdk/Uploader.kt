package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineScope
import me.proton.drive.sdk.entity.ThumbnailType
import java.nio.channels.ReadableByteChannel

/**
 * Close it, and the controllers it returned, before its client: until then the closed client keeps its native
 * callbacks.
 */
interface Uploader : AutoCloseable, Cancellable {

    /** @throws IllegalStateException once this uploader is closed. */
    suspend fun uploadFromStream(
        coroutineScope: CoroutineScope,
        channel: ReadableByteChannel,
        thumbnails: Map<ThumbnailType, ByteArray> = emptyMap(),
        sha1Provider: (() -> ByteArray)? = null,
    ): UploadController
}
