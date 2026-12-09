package me.proton.drive.sdk.internal

import com.google.protobuf.kotlin.toByteString
import kotlinx.coroutines.CancellableContinuation
import me.proton.drive.sdk.LoggerProvider.Level.DEBUG
import me.proton.drive.sdk.ProtonDriveSdkException
import me.proton.drive.sdk.extension.toError
import proton.drive.sdk.ProtonDriveSdk
import java.nio.ByteBuffer
import kotlin.coroutines.resumeWithException

abstract class BaseContinuationResponse<T>(
    private val continuation: CancellableContinuation<T>,
    /** Releases a value that arrives after the caller stopped waiting, so it is not leaked. */
    private val onDropped: ((T) -> Unit)? = null,
    /** Runs on a failed response, whether or not the caller is still waiting. */
    private val onFailed: (() -> Unit)? = null,
) : ResponseCallback {

    private val callSite = CallerException("Called from")

    protected fun parse(data: ByteBuffer, block: (ProtonDriveSdk.Response) -> T) {
        runCatching { ProtonDriveSdk.Response.parseFrom(data) }
            .recoverCatching { error ->
                throw ProtonDriveSdkException(
                    message = "Cannot parse message: ${data.toByteString().toStringUtf8()}",
                    cause = error,
                )
            }
            .mapCatching(block)
            .onSuccess { value ->
                if (continuation.isActive) {
                    continuation.resume(value) { _, droppedValue, _ -> onDropped?.invoke(droppedValue) }
                } else {
                    logger("Cannot resume inactive continuation")
                    onDropped?.invoke(value)
                }
            }
            .onFailure { error ->
                onFailed?.invoke()
                if (continuation.isActive) {
                    continuation.resumeWithException(error)
                } else {
                    logger(
                        "Cannot resume with exception inactive continuation: ${error.message}" +
                            "\n${error.stackTraceToString()}"
                    )
                }
            }
    }

    private fun logger(
        message: String,
    ) = JniBase.globalSdkLogger(DEBUG, "drive.sdk.continuation", message)

    protected fun error(message: String): Nothing = throw ProtonDriveSdkException(
        message = message,
        cause = prepareCallSite(),
        error = null,
    )

    protected fun error(error: ProtonDriveSdk.Error): Nothing = throw ProtonDriveSdkException(
        message = error.message,
        cause = prepareCallSite(),
        error = error.toError(),
    )

    private fun prepareCallSite(): CallerException = callSite.apply {
        // Remove the first few frames that are internal to this function
        stackTrace = stackTrace.dropWhile { element ->
            element.className.startsWith("me.proton.drive.sdk.internal.Jni").not()
        }.toTypedArray()
    }
}
