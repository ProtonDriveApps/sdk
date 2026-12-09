package me.proton.drive.sdk.internal

import me.proton.drive.sdk.converter.UploadResultConverter
import me.proton.drive.sdk.entity.UploadResult
import me.proton.drive.sdk.extension.BooleanResponseCallback
import me.proton.drive.sdk.extension.UnitResponseCallback
import me.proton.drive.sdk.extension.asCallback
import me.proton.drive.sdk.extension.toEntity
import proton.drive.sdk.uploadControllerAwaitCompletionRequest
import proton.drive.sdk.uploadControllerDisposeRequest
import proton.drive.sdk.uploadControllerFreeRequest
import proton.drive.sdk.uploadControllerIsPausedRequest
import proton.drive.sdk.uploadControllerPauseRequest
import proton.drive.sdk.uploadControllerResumeRequest

class JniUploadController internal constructor(owner: JniBaseProtonDriveSdk) : JniBaseProtonDriveSdk(owner) {

    suspend fun awaitCompletion(handle: Long): UploadResult =
        executeOnce("awaitCompletion", UploadResultConverter().asCallback) {
            uploadControllerAwaitCompletion = uploadControllerAwaitCompletionRequest {
                uploadControllerHandle = handle
            }
        }.toEntity()

    suspend fun pause(handle: Long) = executeOnce("pause", UnitResponseCallback) {
        uploadControllerPause = uploadControllerPauseRequest {
            uploadControllerHandle = handle
        }
    }

    suspend fun resume(handle: Long) = executeOnce("resume", UnitResponseCallback) {
        uploadControllerResume = uploadControllerResumeRequest {
            uploadControllerHandle = handle
        }
    }

    suspend fun isPaused(handle: Long) = executeOnce("isPaused", BooleanResponseCallback) {
        uploadControllerIsPaused = uploadControllerIsPausedRequest {
            uploadControllerHandle = handle
        }
    }

    suspend fun dispose(handle: Long) = executeOnce("dispose", UnitResponseCallback) {
        uploadControllerDispose = uploadControllerDisposeRequest {
            uploadControllerHandle = handle
        }
    }

    fun free(handle: Long) {
        // The native free of an upload, unlike a download's, does not wait for it to end, while the upload
        // keeps calling back through its uploader. The release waits for this answer instead. Not a dispose,
        // which would also delete the draft of a paused or failed upload.
        dispatch("awaitCompletion") {
            uploadControllerAwaitCompletion = uploadControllerAwaitCompletionRequest {
                uploadControllerHandle = handle
            }
        }
        dispatchAndRelease("free") {
            uploadControllerFree = uploadControllerFreeRequest {
                uploadControllerHandle = handle
            }
        }
    }
}
