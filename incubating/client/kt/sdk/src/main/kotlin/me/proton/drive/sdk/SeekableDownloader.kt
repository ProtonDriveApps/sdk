package me.proton.drive.sdk

/**
 * A [Downloader] that can open partial reads. Both [FileDownloader] and [PhotosDownloader] implement
 * this interface, but individual files may still lack the information needed to seek.
 */
interface SeekableDownloader : Downloader {

    /**
     * Opens a seekable view of the file's content, for example for video playback. Close the view before
     * this downloader, then close its client.
     * Partial reads do not verify authenticity. Use [Downloader.downloadToStream] for verified content.
     *
     * @param cachedBlockCount how many decrypted blocks to keep, from 1 to [SeekableContent.MAX_CACHED_BLOCK_COUNT].
     * A player that reads from several places of a file at once, such as a movie with subtitles stored apart from its
     * frames, can keep more so that it does not download them again.
     * @throws IllegalArgumentException when [cachedBlockCount] is outside that range.
     * @throws IllegalStateException once this downloader is closed.
     * @throws ProtonDriveSdkException when the file was uploaded without the information needed to seek, with
     * `error.type` equal to `SeekingNotSupportedException`; download the whole file instead. [SeekableContent.read]
     * can fail the same way later, during playback. Other failures, such as a lost connection, have other error
     * types.
     */
    suspend fun seekableContent(cachedBlockCount: Int = SeekableContent.DEFAULT_CACHED_BLOCK_COUNT): SeekableContent
}
