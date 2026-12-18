package me.proton.drive.sdk.internal

import kotlinx.coroutines.CancellableContinuation
import kotlinx.coroutines.suspendCancellableCoroutine
import me.proton.drive.sdk.LoggerProvider.Level.DEBUG
import me.proton.drive.sdk.LoggerProvider.Level.ERROR
import me.proton.drive.sdk.LoggerProvider.Level.VERBOSE
import me.proton.drive.sdk.LoggerProvider.Level.WARN
import me.proton.drive.sdk.extension.handleResponseCallback
import me.proton.drive.sdk.extension.resumeWithReleaseException
import proton.drive.sdk.ProtonDriveSdk.Request
import proton.drive.sdk.RequestKt
import proton.drive.sdk.request
import java.nio.ByteBuffer
import java.util.concurrent.ConcurrentHashMap
import kotlin.coroutines.resumeWithException

/**
 * Sends requests to native code, in order, and keeps alive every native client that native code can still call.
 *
 * Native code holds its clients only weakly, so this holds them instead:
 * - A request is pending until native answers it. Until then its client is in [allPendingClients], which also
 *   keeps this bridge, its owners and the caller's continuation alive through the client's response callback.
 *   A call therefore completes even when nothing else holds its caller.
 * - A permanent client, made by [executePersistent], keeps receiving callbacks after its answer. This bridge holds
 *   it until it is released, which waits for its pending requests and for the bridges that depend on it.
 */
abstract class JniBaseProtonDriveSdk(
    // Native calls of this bridge call back through the owner's permanent clients (a downloader through
    // its client's HTTP, account, metrics and feature flags), so the owner stays alive until this is released.
    private val owner: JniBaseProtonDriveSdk? = null,
) : JniBase() {

    private val queue = TaskQueue { error -> internalLogger(ERROR, "Task failed: ${error.stackTraceToString()}") }
    // Guarded by lock: a pending request can be answered after the queue is closed.
    private val lock = Any()
    private var pendingClients = emptyList<ProtonDriveSdkNativeClient<*>>()
    private var permanentClients = emptyList<ProtonDriveSdkNativeClient<*>>()
    private var dependents = 0
    private var closing = false
    private var releaseWhenIdle = false
    private var released = false

    init {
        owner?.hold(dependent = javaClass.simpleName)
    }

    /** Sends a request nobody waits for; the release still waits for its answer. */
    internal fun dispatch(
        name: String,
        block: RequestKt.Dsl.() -> Unit,
    ) = submit(onDropped = { logDropped("dispatch", name) }) {
        send(oneShotClient(name, response = {}), request(block))
    }

    internal fun dispatchAndRelease(
        name: String,
        block: RequestKt.Dsl.() -> Unit,
    ) = closeThen(onDropped = { logDropped("dispatchAndRelease", name) }) {
        // Pending until answered, so the release waits for it: a native free can still call back, e.g. a metric.
        send(oneShotClient(name, response = {}), request(block))
        internalReleaseAll()
    }

    internal suspend fun <T> executeOnce(
        name: String,
        callback: (CancellableContinuation<T>) -> ResponseCallback,
        block: RequestKt.Dsl.() -> Unit,
    ): T = suspendCancellableCoroutine { continuation ->
        // Created here to capture the caller's stack trace
        val response = callback(continuation)
        submit(onDropped = { continuation.resumeWithReleaseException("executeOnce ${method(name)}") }) {
            // A request that failed before dispatch has no callback to resume the caller for cleanup.
            runCatching {
                val payload = request(block)
                val client = oneShotClient(name, response)
                runCatching { send(client, payload) }
                    .onFailure { client.release() }
                    .getOrThrow()
            }.onFailure { continuation.resumeWithException(it) }
        }
    }

    @Suppress("LongParameterList")
    internal suspend fun <T, E> executeEnumerate(
        name: String,
        callback: (CancellableContinuation<T>) -> ResponseCallback,
        yield: suspend (E) -> Unit,
        parser: (ByteBuffer) -> E,
        coroutineScopeProvider: CoroutineScopeProvider,
        sha1ForIdProvider: suspend (String) -> ByteArray = { error("sha1ForIdProvider not configured for $name") },
        block: RequestKt.Dsl.() -> Unit,
    ): T = suspendCancellableCoroutine { continuation ->
        // Created here to capture the caller's stack trace
        val response = callback(continuation)
        submit(onDropped = { continuation.resumeWithReleaseException("executeEnumerate ${method(name)}") }) {
            val client = ProtonDriveSdkNativeClient(
                name = method(name),
                response = answerOnce(response),
                yieldHandler = YieldHandler.create(yield, parser),
                sha1ForIdProvider = sha1ForIdProvider,
                logger = internalLogger,
                coroutineScopeProvider = coroutineScopeProvider,
            )
            send(client, request(block))
        }
    }

    /** Creates a native object whose client keeps serving its callbacks until this bridge is released. */
    internal suspend fun <T> executePersistent(
        name: String,
        callback: (CancellableContinuation<T>) -> ResponseCallback,
        clientBuilder: (ClientResponseCallback<ProtonDriveSdkNativeClient<Nothing>>) -> ProtonDriveSdkNativeClient<Nothing>,
        requestBuilder: (ProtonDriveSdkNativeClient<Nothing>) -> Request,
        // Runs when native will never answer, so [callback] cannot run either.
        onNotSent: () -> Unit = {},
    ): T = suspendCancellableCoroutine { continuation ->
        val client = runCatching { clientBuilder(answerPermanent(callback(continuation))) }
            .onFailure { onNotSent() }
            .getOrThrow()
        submit(onDropped = {
            client.release()
            onNotSent()
            continuation.resumeWithReleaseException("executePersistent ${method(name)}")
        }) {
            synchronized(lock) { permanentClients += client }
            runCatching { send(client, requestBuilder(client)) }
                .onFailure { onNotSent() }
                .getOrThrow()
        }
    }

    /**
     * Starts a transfer whose controller bridge already holds this one. The controller is freed, or released when
     * none was created, however the start ends: also when native answers after the caller stopped waiting, since
     * the transfer then runs and calls back through this bridge until the controller's free.
     */
    internal suspend fun executeTransfer(
        name: String,
        freeController: (Long) -> Unit,
        releaseController: () -> Unit,
        clientBuilder: (ClientResponseCallback<ProtonDriveSdkNativeClient<Nothing>>) -> ProtonDriveSdkNativeClient<Nothing>,
        requestBuilder: (ProtonDriveSdkNativeClient<Nothing>) -> Request,
    ): Long = executePersistent(
        name = name,
        callback = handleResponseCallback(free = freeController, release = releaseController),
        clientBuilder = clientBuilder,
        requestBuilder = requestBuilder,
        onNotSent = releaseController,
    )

    /** Releases without a native request, for subclasses that have nothing to free. */
    internal fun releaseAll() = closeThen(onDropped = {}) { internalReleaseAll() }

    // Refuses new dependents from now on, not once the queue reaches the release: a dependent made in between
    // would call native with the handle being freed.
    private fun closeThen(onDropped: () -> Unit, task: () -> Unit) {
        synchronized(lock) { closing = true }
        submit(onDropped, task)
    }

    // Runs [task] on the queue, or [onDropped] once this bridge is released.
    private fun submit(onDropped: () -> Unit, task: () -> Unit) {
        val submitted = queue.submit {
            if (queue.isClosed) onDropped() else task()
        }
        if (!submitted) onDropped()
    }

    private fun oneShotClient(name: String, response: ResponseCallback) = ProtonDriveSdkNativeClient<Nothing>(
        name = method(name),
        response = answerOnce(response),
        logger = internalLogger,
    )

    private fun <E> answerOnce(response: ResponseCallback): ClientResponseCallback<ProtonDriveSdkNativeClient<E>> =
        { client, buffer ->
            client.release()
            settle(client)
            response(buffer)
        }

    private fun <E> answerPermanent(response: ResponseCallback): ClientResponseCallback<ProtonDriveSdkNativeClient<E>> =
        { client, buffer ->
            settle(client)
            response(buffer)
        }

    private fun send(client: ProtonDriveSdkNativeClient<*>, request: Request) {
        synchronized(lock) { pendingClients += client }
        allPendingClients += client
        // Native never answers a request it did not get, which would otherwise stay pending for the process.
        runCatching { client.handleRequest(request) }
            .onFailure { settle(client) }
            .getOrThrow()
    }

    private fun settle(client: ProtonDriveSdkNativeClient<*>) {
        allPendingClients -= client
        releaseIfIdle { pendingClients -= client }
    }

    private fun hold(dependent: String) {
        synchronized(lock) {
            check(!closing) { "Cannot create $dependent for ${javaClass.simpleName} after release" }
            dependents++
        }
    }

    private fun releaseHold() = releaseIfIdle { dependents-- }

    private inline fun releaseIfIdle(update: () -> Unit) {
        val idle = synchronized(lock) {
            update()
            takePermanentClientsIfIdle()
        } ?: return
        internalLogger(VERBOSE, "Releasing all for ${javaClass.simpleName}")
        idle.forEach { permanentClient -> permanentClient.release() }
        owner?.releaseHold()
    }

    private fun takePermanentClientsIfIdle(): List<ProtonDriveSdkNativeClient<*>>? {
        if (!releaseWhenIdle || released || pendingClients.isNotEmpty() || dependents > 0) return null
        released = true
        return permanentClients.also { permanentClients = emptyList() }
    }

    private fun logDropped(operation: String, name: String) {
        internalLogger(WARN, "Dropped $operation ${method(name)}, cannot dispatch after release")
    }

    private fun internalReleaseAll() {
        queue.close()
        releaseIfIdle { releaseWhenIdle = true }
        val waiting = synchronized(lock) {
            if (released) {
                null
            } else {
                "${pendingClients.size} pending clients ${pendingClients.map { it.name }}, $dependents dependents"
            }
        } ?: return
        // Not a warning: closing a transfer and then its owner waits for the transfer's own release.
        internalLogger(DEBUG, "Releasing ${javaClass.simpleName} once these finish: $waiting")
    }

    private companion object {
        val allPendingClients: MutableSet<ProtonDriveSdkNativeClient<*>> = ConcurrentHashMap.newKeySet()
    }
}
