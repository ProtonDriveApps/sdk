package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineScope
import java.nio.channels.WritableByteChannel

/**
 * For partial reads, check whether this downloader is a [SeekableDownloader].
 *
 * Close it, and the controllers it returned, before its client: until then the closed client keeps its native
 * callbacks.
 */
interface Downloader : AutoCloseable, Cancellable {

    /** @throws IllegalStateException once this downloader is closed. */
    suspend fun downloadToStream(
        coroutineScope: CoroutineScope,
        channel: WritableByteChannel,
    ): DownloadController
}
