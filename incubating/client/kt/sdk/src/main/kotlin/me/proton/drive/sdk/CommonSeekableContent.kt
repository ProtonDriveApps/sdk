package me.proton.drive.sdk

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.supervisorScope
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import me.proton.drive.sdk.internal.SeekableStreamBridge
import java.nio.ByteBuffer
import java.util.concurrent.atomic.AtomicBoolean

internal class CommonSeekableContent(
    parent: SdkNode,
    private val handle: Long,
    private val bridge: SeekableStreamBridge,
    private val createCancellationTokenSource: suspend () -> CancellationTokenSource =
        ProtonDriveSdk::cancellationTokenSource,
    cancelDispatcher: CoroutineDispatcher = Dispatchers.Default
) : SdkNode(parent), SeekableContent {

    private val closed = AtomicBoolean(false)

    @Volatile
    private var length: Long? = null

    private val lock = Mutex()
    private val freed = AtomicBoolean(false)
    private val cancelScope = CoroutineScope(SupervisorJob() + cancelDispatcher)

    @Volatile
    private var inFlightRead: InFlightRead? = null

    // Guarded by the lock. A read that failed or was cancelled may still have moved the native position.
    private var position = 0L
    private var positionUncertain = false

    override suspend fun length(): Long {
        checkOpen()
        return length ?: exclusive { length ?: bridge.length(handle).also { length = it } }
    }

    override suspend fun seek(position: Long) {
        require(position >= 0) { "The position cannot be negative" }
        exclusive {
            bridge.seek(handle, position)
            this.position = position
            positionUncertain = false
        }
    }

    override suspend fun read(buffer: ByteBuffer): Int {
        require(buffer.isDirect && !buffer.isReadOnly) { "The buffer must be direct and writable" }
        return exclusive {
            if (!buffer.hasRemaining()) return@exclusive 0
            if (positionUncertain) bridge.seek(handle, position)
            positionUncertain = true
            val bytesRead = readToBuffer(buffer)
            buffer.position(buffer.position() + bytesRead)
            position += bytesRead
            positionUncertain = false
            if (bytesRead == 0) -1 else bytesRead
        }
    }

    private suspend fun readToBuffer(buffer: ByteBuffer): Int =
        withContext(NonCancellable) { createCancellationTokenSource() }.use { source ->
            val inFlight = InFlightRead(source)
            inFlightRead = inFlight
            try {
                awaitNative(inFlight::cancel) {
                    if (closed.get()) inFlight.cancel()
                    bridge.read(handle, buffer, source.handle)
                }
            } finally {
                withContext(NonCancellable) { inFlight.finish() }
                inFlightRead = null
            }
        }

    // Never blocks: a read in flight is cancelled and frees the handle when it lets go of the lock.
    override fun close() {
        if (closed.compareAndSet(false, true)) {
            inFlightRead?.let { inFlight -> cancelScope.launch { runCatching { inFlight.cancel() } } }
            freeIfClosed()
        }
        super.close()
    }

    // The last to let go of the lock frees the handle: the holder checks after unlocking, close() after the flag.
    private suspend fun <T> exclusive(block: suspend () -> T): T {
        try {
            return lock.withLock {
                checkOpen()
                block()
            }
        } finally {
            freeIfClosed()
        }
    }

    private fun freeIfClosed() {
        if (closed.get() && lock.tryLock()) {
            try {
                freeOnce()
            } finally {
                lock.unlock()
            }
        }
    }

    private fun freeOnce() {
        if (freed.compareAndSet(false, true)) bridge.free(handle)
    }

    private fun checkOpen() {
        check(!closed.get()) { "The seekable content is closed" }
    }

    // Cancelling and finishing exclude each other, so the source is never cancelled after the read has freed it.
    private class InFlightRead(private val source: CancellationTokenSource) {
        private val guard = Mutex()
        private var finished = false

        suspend fun cancel() = guard.withLock { if (!finished) source.cancel() }

        suspend fun finish() = guard.withLock { finished = true }
    }
}

internal suspend fun openSeekableContent(
    parent: SdkNode,
    bridge: SeekableStreamBridge,
    createSource: suspend () -> CancellationTokenSource = { ProtonDriveSdk.cancellationTokenSource() },
    openStream: suspend (cancellationTokenSourceHandle: Long) -> Long,
): SeekableContent {
    var openedHandle = 0L
    return try {
        currentCoroutineContext().ensureActive()
        withContext(NonCancellable) { createSource() }.use { source ->
            awaitNative(source::cancel) { openedHandle = openStream(source.handle) }
        }
        currentCoroutineContext().ensureActive()
        check(openedHandle != 0L) { "No seekable stream was created" }
        CommonSeekableContent(parent, openedHandle, bridge, createCancellationTokenSource = createSource)
    } catch (error: Throwable) {
        runCatching {
            if (openedHandle == 0L) bridge.releaseWithoutHandle() else bridge.free(openedHandle)
        }.onFailure { error.addSuppressed(it) }
        throw error
    }
}

// The scope waits for native even on cancellation: a late open can return a handle and a read can still write.
private suspend fun <T> awaitNative(cancel: suspend () -> Unit, call: suspend () -> T): T {
    // The scope can rethrow a different cancellation exception than pending.await().
    var cancelFailure: Throwable? = null
    return runCatching {
        supervisorScope {
            val pending = async { withContext(NonCancellable) { call() } }
            try {
                pending.await()
            } finally {
                if (!isActive) withContext(NonCancellable) {
                    cancelFailure = runCatching { cancel() }.exceptionOrNull()
                }
            }
        }
    }.onFailure { error -> cancelFailure?.let(error::addSuppressed) }.getOrThrow()
}

internal fun requireCachedBlockCount(cachedBlockCount: Int) {
    require(cachedBlockCount in 1..SeekableContent.MAX_CACHED_BLOCK_COUNT) {
        "The number of cached blocks must be between 1 and ${SeekableContent.MAX_CACHED_BLOCK_COUNT}"
    }
}
