package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.Flow
import me.proton.drive.sdk.entity.UploadResult

/**
 * Close it before its uploader and client, also once the upload ended: until then the closed client keeps its
 * native callbacks.
 */
interface UploadController : AutoCloseable, Cancellable {

    val progressFlow: Flow<ProgressUpdate?>

    suspend fun awaitCompletion(): UploadResult
    suspend fun tryResume(coroutineScope: CoroutineScope): Boolean
    suspend fun pause()
    suspend fun isPaused(): Boolean
    suspend fun dispose()
}
