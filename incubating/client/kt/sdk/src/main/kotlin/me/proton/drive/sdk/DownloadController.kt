package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.Flow

/**
 * Close it before its downloader and client, also once the download ended: until then the closed client keeps
 * its native callbacks.
 */
interface DownloadController : AutoCloseable, Cancellable {

    val progressFlow: Flow<ProgressUpdate?>

    suspend fun awaitCompletion()
    suspend fun pause()
    suspend fun tryResume(coroutineScope: CoroutineScope): Boolean
    suspend fun isPaused(): Boolean
    suspend fun isDownloadCompleteWithVerificationIssue(): Boolean
}
