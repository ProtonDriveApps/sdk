package me.proton.drive.sdk.internal

import java.nio.ByteBuffer

internal interface SeekableStreamBridge {
    suspend fun length(handle: Long): Long

    suspend fun seek(handle: Long, position: Long): Long

    /**
     * Writes into the buffer's remaining range and returns the count without moving its position.
     * The caller must keep waiting for the response after requesting cancellation through the source handle.
     */
    suspend fun read(
        handle: Long,
        buffer: ByteBuffer,
        cancellationTokenSourceHandle: Long
    ): Int

    fun releaseWithoutHandle()

    fun free(handle: Long)
}
