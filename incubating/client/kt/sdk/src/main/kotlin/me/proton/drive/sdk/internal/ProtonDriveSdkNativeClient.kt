package me.proton.drive.sdk.internal

import com.google.protobuf.Any
import com.google.protobuf.Int32Value
import com.google.protobuf.Int64Value
import com.google.protobuf.StringValue
import com.google.protobuf.bytesValue
import com.google.protobuf.kotlin.toByteString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import me.proton.drive.sdk.LoggerProvider.Level
import me.proton.drive.sdk.LoggerProvider.Level.DEBUG
import me.proton.drive.sdk.LoggerProvider.Level.ERROR
import me.proton.drive.sdk.LoggerProvider.Level.VERBOSE
import me.proton.drive.sdk.LoggerProvider.Level.WARN
import me.proton.drive.sdk.extension.asAny
import me.proton.drive.sdk.extension.decodeToString
import me.proton.drive.sdk.extension.toProtonSdkError
import proton.drive.sdk.ProtonDriveSdk
import proton.drive.sdk.ProtonDriveSdk.HttpRequest
import proton.drive.sdk.ProtonDriveSdk.HttpResponse
import proton.drive.sdk.ProtonDriveSdk.MetricEvent
import proton.drive.sdk.ProtonDriveSdk.Response
import proton.drive.sdk.ProtonDriveSdk.StreamSeekRequest
import proton.drive.sdk.response
import java.nio.ByteBuffer
import java.util.concurrent.atomic.AtomicBoolean

class ProtonDriveSdkNativeClient<E> internal constructor(
    val name: String,
    val response: ClientResponseCallback<ProtonDriveSdkNativeClient<E>> = { _, _ -> error("response not configured for $name") },
    val callback: (ByteBuffer) -> Unit = { error("callback not configured for $name") },
    val yieldHandler: YieldHandler<E> = YieldHandler.notConfigured(name),
    val read: suspend (ByteBuffer) -> Int = { error("read not configured for $name") },
    val write: suspend (ByteBuffer) -> Unit = { error("write not configured for $name") },
    val seek: (suspend (Long, Int) -> Long)? = null,
    val dispose: (suspend () -> Unit) = { error("dispose not configured for $name") },
    val httpClientRequest: suspend (HttpRequest) -> HttpResponse = { error("httpClientRequest not configured for $name") },
    val readHttpBody: suspend (ByteBuffer) -> Int = { error("readHttpBody not configured for $name") },
    val accountRequest: suspend (ProtonDriveSdk.AccountRequest) -> Any = { error("accountRequest not configured for $name") },
    val progress: suspend (ProtonDriveSdk.ProgressUpdate) -> Unit = { error("progress not configured for $name") },
    val recordMetric: suspend (MetricEvent) -> Unit = { error("recordMetric not configured for $name") },
    val featureEnabled: suspend (String) -> Boolean = { error("featureEnabled not configured for $name") },
    val sha1Provider: suspend () -> ByteArray = { error("sha1Provider not configured for $name") },
    val sha1ForIdProvider: suspend (String) -> ByteArray = { error("sha1ForIdProvider not configured for $name") },
    val logger: (Level, String) -> Unit = { _, _ -> },
    private val coroutineScopeProvider: CoroutineScopeProvider = { null },
    // Replaced in unit tests, which run without the native library.
    createWeakReference: (ProtonDriveSdkNativeClient<E>) -> Long = JniWeakReference::create,
) {
    private val clientWeakRef: Long = createWeakReference(this)
    private val released = AtomicBoolean(false)
    private val weakReferenceLock = Any()
    val inactiveJobWeakReferences = ArrayDeque<Long>()

    private val byteArrayPointers = ByteArrayPointers()

    fun release() {
        if (released.compareAndSet(false, true)) {
            JniWeakReference.delete(clientWeakRef)
            byteArrayPointers.releaseAll()
            synchronized(weakReferenceLock) {
                inactiveJobWeakReferences.forEach { ref ->
                    JniWeakReference.delete(ref)
                }
                inactiveJobWeakReferences.clear()
            }
        } else {
            logger(VERBOSE, "Native client for $name already release")
        }
    }

    fun handleRequest(
        request: ProtonDriveSdk.Request,
    ) {
        logger(VERBOSE, "handle request ${request.payloadCase.name} for $name")
        handleRequest(clientWeakRef, request.toByteArray())
    }

    fun handleResponse(
        sdkHandle: Long,
        response: Response,
    ) {
        if (response.hasValue()) {
            logger(VERBOSE, "handle response value: ${response.value.typeUrl} for $name")
        } else {
            if (response.resultCase == Response.ResultCase.ERROR) {
                logger(VERBOSE, "handle response ${response.resultCase.name} for $name (${response.error.message})")
            } else {
                logger(VERBOSE, "handle response ${response.resultCase.name} for $name")
            }
        }
        handleResponse(sdkHandle, response.toByteArray())
    }

    fun getByteArrayPointer(data: ByteArray): Long = byteArrayPointers.allocate(data)

    fun asWeakReference(): Long = clientWeakRef

    @Suppress("unused") // Called by JNI
    fun onResponse(data: ByteBuffer) {
        logger(VERBOSE, "response for $name of size: ${data.capacity()}")
        response(this, data)
    }

    @Suppress("unused") // Called by JNI
    fun onCallback(data: ByteBuffer) {
        logger(VERBOSE, "callback for $name of size: ${data.capacity()}")
        callback(data)
    }

    /**
     * Hands the value to its enumeration's flow before returning, so the app gets values in the order native yields
     * them, and native waits while the flow has no room. A value that fails to parse or map fails the flow.
     */
    @Suppress("TooGenericExceptionCaught", "unused") // Called by JNI
    fun onYield(data: ByteBuffer) {
        try {
            logger(VERBOSE, "yield for $name of size: ${data.capacity()}")
            val scope = coroutineScope("yield")
            if (!scope.isActive) {
                logger(DEBUG, "Yield for $name dropped, its enumeration has ended")
                return
            }
            // data is only valid during this call.
            val value = runCatching { yieldHandler.parser(data) }
            // Runs here up to its first suspension, the send into the flow, so a value is in the flow before native
            // yields the next one even when this does not wait for it below.
            val delivery = scope.launch(start = CoroutineStart.UNDISPATCHED) {
                yieldHandler.callback(value.getOrThrow())
            }
            delivery.invokeOnCompletion { error ->
                when (error) {
                    null -> Unit
                    is CancellationException -> logger(DEBUG, "Yield for $name was cancelled")
                    else -> logger(WARN, "Yield for $name failed its enumeration: ${error.stackTraceToString()}")
                }
            }
            // Native yields on a request queue when it needs no await first. Waiting there would hold back the
            // requests behind it, which the app may be waiting for while it collects.
            if (!TaskQueue.isRunningTask) {
                runBlocking(Dispatchers.Unconfined) { delivery.join() }
            }
        } catch (error: NoCoroutineScopeException) {
            logger(ERROR, "Error while scheduling yield")
            logger(ERROR, error.stackTraceToString())
        } catch (error: Exception) {
            logger(ERROR, "Error while delivering yield")
            logger(ERROR, error.stackTraceToString())
        }
    }

    @Suppress("unused") // Called by JNI
    fun onProgress(data: ByteBuffer) = dispatchParsedCallback(
        callback = "progress",
        data = data,
        parser = ProtonDriveSdk.ProgressUpdate::parseFrom,
        block = progress,
    )

    @Suppress("unused") // Called by JNI
    fun onRead(buffer: ByteBuffer, sdkHandle: Long): Long = onOperation("read", sdkHandle) {
        logger(VERBOSE, "read for $name of size: ${buffer.capacity()}")
        val bytesRead = read(buffer).takeUnless { it < 0 } ?: 0
        logger(VERBOSE, "$bytesRead bytes read for $name")
        response { value = Int32Value.of(bytesRead).asAny("google.protobuf.Int32Value") }
    }?.trackWeakReference() ?: 0

    @Suppress("unused") // Called by JNI
    fun onWrite(data: ByteBuffer, sdkHandle: Long): Long = onOperation("write", sdkHandle) {
        logger(VERBOSE, "write for $name of size: ${data.capacity()}")
        write(data)
        response {}
    }?.trackWeakReference() ?: 0

    @Suppress("unused") // Called by JNI
    fun onSeek(data: ByteBuffer, sdkHandle: Long) {
        onRequest(
            operation = "seek",
            data = data,
            sdkHandle = sdkHandle,
            parser = StreamSeekRequest::parseFrom,
        ) { request ->
            checkNotNull(seek) { "seek not configured for $name" }
            logger(VERBOSE, "seek for $name: offset=${request.offset}, origin=${request.origin}")
            val newPosition = seek(request.offset, request.origin)
            logger(VERBOSE, "seek result for $name: newPosition=$newPosition")
            response { value = Int64Value.of(newPosition).asAny("google.protobuf.Int64Value") }
        }
    }

    @Suppress("unused") // Called by JNI
    fun onSendHttpRequest(
        data: ByteBuffer,
        sdkHandle: Long,
    ): Long = onRequest(
        operation = "http-request",
        data = data,
        sdkHandle = sdkHandle,
        parser = HttpRequest::parseFrom,
    ) { httpRequest ->
        logger(
            VERBOSE,
            "send http request for ${httpRequest.method} ${httpRequest.url} of size: ${data.capacity()}"
        )
        val httpResponse = httpClientRequest(httpRequest)
        logger(
            VERBOSE,
            "receive http response ${httpResponse.statusCode} for ${httpRequest.method} ${httpRequest.url}"
        )
        response { value = httpResponse.asAny("proton.drive.sdk.HttpResponse") }
    }?.trackWeakReference() ?: 0

    @Suppress("unused") // Called by JNI
    fun onHttpResponseRead(buffer: ByteBuffer, sdkHandle: Long) {
        onOperation("http-response", sdkHandle) {
            logger(VERBOSE, "http response read for $name of size: ${buffer.capacity()}")
            val bytesRead = readHttpBody(buffer).takeUnless { it < 0 } ?: 0
            logger(VERBOSE, "$bytesRead bytes read for http response $name")
            response { value = Int32Value.of(bytesRead).asAny("google.protobuf.Int32Value") }
        }
    }

    @Suppress("unused") // Called by JNI
    fun onAccountRequest(
        data: ByteBuffer,
        sdkHandle: Long,
    ) {
        onRequest(
            operation = "request",
            data = data,
            sdkHandle = sdkHandle,
            parser = ProtonDriveSdk.AccountRequest::parseFrom,
        ) { accountRequest ->
            logger(VERBOSE, "request for ${accountRequest.payloadCase.name} of size: ${data.capacity()}")
            val response = accountRequest(accountRequest)
            response { value = response }
        }
    }

    @Suppress("TooGenericExceptionCaught", "unused") // Called by JNI
    fun onRecordMetric(data: ByteBuffer) = dispatchParsedCallback(
        callback = "recordMetric",
        data = data,
        parser = MetricEvent::parseFrom,
        block = recordMetric,
    )

    @Suppress("TooGenericExceptionCaught", "unused") // Called by JNI
    fun onFeatureEnabled(data: ByteBuffer): Long = onFunction(
        operation = "featureEnabled",
        data = data,
        parser = { buffer -> buffer.decodeToString() },
        fallback = { 0L },
    ) { name ->
        runCatching {
            if (featureEnabled(name)) 1L else 0L
        }.getOrElse { error ->
            logger(WARN, "Cannot get feature flag $name")
            logger(WARN, error.stackTraceToString())
            0L
        }
    }

    @Suppress("TooGenericExceptionCaught", "unused") // Called by JNI
    fun onSha1(output: ByteBuffer): Unit = onFunction(operation = "sha1Provider", fallback = { }) {
        runCatching {
            val sha1 = sha1Provider()
            if (output.capacity() < sha1.size) {
                logger(WARN, "SHA1 output buffer too small: ${output.capacity()} < ${sha1.size}")
                return@onFunction
            }
            output.put(sha1)
            Unit
        }.onFailure { error ->
            logger(WARN, "Cannot get expected SHA1")
            logger(WARN, error.stackTraceToString())
        }
    }

    @Suppress("unused") // Called by JNI
    fun onSha1Request(
        data: ByteBuffer,
        sdkHandle: Long,
    ) {
        onRequest(
            operation = "sha1ForIdProvider",
            data = data,
            sdkHandle = sdkHandle,
            parser = StringValue::parseFrom,
        ) { request ->
            val sha1 = sha1ForIdProvider(request.value)
            response { value = bytesValue { value = sha1.toByteString() }.asAny("google.protobuf.BytesValue") }
        }
    }

    @Suppress("unused") // Called by JNI
    fun onDispose() {
        logger(VERBOSE, "dispose for $name")
        runBlocking(Dispatchers.Unconfined) {
            dispose()
        }
    }

    @Suppress("TooGenericExceptionCaught")
    private fun <R> onFunction(
        operation: String,
        fallback: () -> R,
        block: suspend () -> R
    ): R = runBlocking(Dispatchers.Unconfined) {
        // The scope can be cancelled while the call is in flight, and this returns into JNI.
        try {
            coroutineScope(operation).async { block() }.await()
        } catch (error: Exception) {
            logger(WARN, "Error while $operation")
            logger(WARN, error.stackTraceToString())
            fallback()
        }
    }

    @Suppress("TooGenericExceptionCaught")
    private fun <T, R> onFunction(
        operation: String,
        data: ByteBuffer,
        parser: (ByteBuffer) -> T,
        fallback: () -> R,
        block: suspend (T) -> R
    ): R = runBlocking(Dispatchers.Unconfined) {
        try {
            val value = parser(data)
            coroutineScope(operation).async { block(value) }.await()
        } catch (error: Exception) {
            logger(WARN, "Error while $operation")
            logger(WARN, error.stackTraceToString())
            fallback()
        }
    }

    private inner class ResponseOnce(private val operation: String) {
        private val responseSent = java.util.concurrent.atomic.AtomicBoolean(false)

        operator fun invoke(sdkHandle: Long, response: Response) {
            if (responseSent.compareAndSet(false, true)) {
                handleResponse(sdkHandle, response)
            } else {
                logger(WARN, "Response already sent for $operation")
            }
        }
    }

    @Suppress("TooGenericExceptionCaught")
    private fun onOperation(
        operation: String,
        sdkHandle: Long,
        responseOnce: ResponseOnce = ResponseOnce(operation),
        block: suspend () -> Response,
    ): Job? = try {
        coroutineScope(operation).launch(Dispatchers.IO) {
            try {
                val response = block()
                withContext(Dispatchers.Unconfined) {
                    responseOnce(sdkHandle, response)
                }
            } catch (error: CancellationException) {
                throw error
            } catch (error: Exception) {
                withContext(Dispatchers.Unconfined) {
                    responseOnce(sdkHandle, response {
                        this@response.error = error.toProtonSdkError("Error while executing $operation")
                    })
                }
            }
        }.also { job ->
            job.invokeOnCompletion { error ->
                if (error is CancellationException) {
                    logger(DEBUG, "Operation $operation was cancelled")
                    responseOnce(sdkHandle, response {
                        this@response.error =
                            error.toProtonSdkError("Operation $operation was cancelled")
                    })
                }
            }
        }
    } catch (error: Exception) {
        handleResponse(sdkHandle, response {
            this@response.error = error.toProtonSdkError(
                "Error while scheduling $operation"
            )
        })
        null
    }

    @Suppress("TooGenericExceptionCaught")
    private fun <T> onRequest(
        operation: String,
        data: ByteBuffer,
        sdkHandle: Long,
        parser: (ByteBuffer) -> T,
        responseOnce: ResponseOnce = ResponseOnce(operation),
        block: suspend (T) -> Response
    ): Job? = try {
        // parsing of protobuf needs to be done serially
        val request = parser(data)
        onOperation(operation, sdkHandle, responseOnce) { block(request) }
    } catch (error: Exception) {
        responseOnce(sdkHandle, response {
            this@response.error = error.toProtonSdkError(
                "Error while parsing request for $operation"
            )
        })
        null
    }

    @Suppress("TooGenericExceptionCaught")
    private fun <T> dispatchParsedCallback(
        callback: String,
        data: ByteBuffer,
        parser: (ByteBuffer) -> T,
        block: suspend (T) -> Unit
    ) {
        try {
            logger(VERBOSE, "$callback for $name of size: ${data.capacity()}")
            // parsing of protobuf needs to be done serially
            val value = parser(data)
            coroutineScope(callback).launch {
                try {
                    block(value)
                } catch (error: CancellationException) {
                    throw error
                } catch (error: Exception) {
                    logger(WARN, "Error while $callback")
                    logger(WARN, error.stackTraceToString())
                }
            }.invokeOnCompletion { error ->
                if (error is CancellationException) {
                    logger(DEBUG, "Callback $callback was cancelled")
                }
            }
        } catch (error: NoCoroutineScopeException) {
            logger(ERROR, "Error while scheduling $callback")
            logger(ERROR, error.stackTraceToString())
        } catch (error: Exception) {
            logger(ERROR, "Error while parsing value for $callback")
            logger(ERROR, error.stackTraceToString())
        }

    }

    private fun coroutineScope(operation: String): CoroutineScope {
        val scope = coroutineScopeProvider()
        if (scope == null) {
            throw NoCoroutineScopeException(
                "No coroutineScope was provided to ${javaClass.simpleName}, cannot execute $operation"
            )
        }
        if (!scope.isActive) {
            logger(DEBUG, "CoroutineScope not active for $operation")
        }
        return scope
    }

    private fun Job.trackWeakReference(): Long = JniWeakReference.create(this).also { ref ->
        invokeOnCompletion {
            synchronized(weakReferenceLock) {
                inactiveJobWeakReferences.addLast(ref)
                // Clean up oldest refs if we exceed the limit
                while (inactiveJobWeakReferences.size > MAX_INACTIVE_JOB_WEAK_REFERENCES) {
                    inactiveJobWeakReferences.removeFirstOrNull()?.let { oldestRef ->
                        JniWeakReference.delete(oldestRef)
                    }
                }
            }
        }
    }

    @Suppress("TooManyFunctions")
    companion object {
        private const val MAX_INACTIVE_JOB_WEAK_REFERENCES = 128

        @JvmStatic
        external fun handleRequest(ref: Long, request: ByteArray)

        @JvmStatic
        external fun handleResponse(sdkHandle: Long, response: ByteArray)

        @JvmStatic
        external fun getReadPointer(): Long

        @JvmStatic
        external fun getWritePointer(): Long

        @JvmStatic
        external fun getSeekPointer(): Long

        @JvmStatic
        external fun getYieldPointer(): Long

        @JvmStatic
        external fun getProgressPointer(): Long

        @JvmStatic
        external fun getHttpClientRequestPointer(): Long

        @JvmStatic
        external fun getHttpResponseReadPointer(): Long

        @JvmStatic
        external fun getAccountRequestPointer(): Long

        @JvmStatic
        external fun getRecordMetricPointer(): Long

        @JvmStatic
        external fun getFeatureEnabledPointer(): Long

        @JvmStatic
        external fun getSha1Pointer(): Long

        @JvmStatic
        external fun getSha1RequestPointer(): Long

        @JvmStatic
        external fun getDisposePointer(): Long

        @JvmStatic
        external fun getCallbackPointer(): Long
    }
}
