import Foundation

/// A read-only, seekable view of a file's content, for playing a video or reading part of a file without
/// downloading all of it.
///
/// Only the blocks that are read are downloaded, nothing is read ahead, and the last few blocks are kept, so
/// reading on within a block does not download it again. The authenticity of the content is not checked: blocks are
/// only decrypted, and neither their signatures nor the file's signed manifest are verified. Download the whole file
/// for verified content.
///
/// Calls are serialized: a seek during a read waits for it, and the read returns data from its starting
/// position. Closing during a read requests cancellation and returns immediately. If `close()` or the calling task
/// requests cancellation during a native read, the read waits for the native response before returning or throwing.
/// A failed or cancelled read leaves the content position unchanged.
///
/// Calls after `close()` throw a `ProtonDriveSDKError` whose `type` is `ObjectDisposedException`, and invalid
/// arguments one whose `type` is `ArgumentOutOfRangeException`.
public final class SeekableContent: Sendable {

    /// How many decrypted blocks are kept when the app does not ask for another number.
    public static let defaultCachedBlockCount = 2

    /// The most decrypted blocks an app can ask to keep. Each block usually takes 4 MiB of memory.
    public static let maxCachedBlockCount = 16

    static func checkCachedBlockCount(_ cachedBlockCount: Int) throws {
        guard (1...maxCachedBlockCount).contains(cachedBlockCount) else {
            throw ProtonDriveSDKError.seekableContent(
                .argumentOutOfRange,
                "The number of cached blocks must be between 1 and \(maxCachedBlockCount)"
            )
        }
    }

    let stream: SeekableStream

    init(
        streamHandle: ObjectHandle,
        bridge: any SeekableStreamBridge,
        makeCancellationSource: @escaping @Sendable () async throws -> any ReadCancellationSource,
        scheduleCancel: @escaping CancelScheduler = scheduleCancelInTask
    ) {
        self.stream = SeekableStream(
            handle: streamHandle,
            bridge: bridge,
            makeCancellationSource: makeCancellationSource,
            scheduleCancel: scheduleCancel
        )
    }

    deinit {
        let stream = self.stream
        Task { await stream.close() }
    }

    /// The length of the file's decrypted content in bytes.
    public func length() async throws -> Int64 {
        try await stream.length()
    }

    /// Moves to `position`, counted from the start of the content. Reads past the end return zero.
    public func seek(to position: Int64) async throws {
        guard position >= 0 else {
            throw ProtonDriveSDKError.seekableContent(.argumentOutOfRange, "The position cannot be negative")
        }
        try await stream.seek(to: position)
    }

    /// Writes bytes from the current position into `buffer` and advances by the number of bytes written.
    /// Returns that count, or 0 at the end of the content or if `buffer` is empty. A read may stop at a block
    /// boundary, and writes at most `Int32.max` bytes per call.
    ///
    /// Keep the buffer valid, writable, and exclusively available to this call until it returns or throws,
    /// including after requesting cancellation. The buffer's contents may change on failure or cancellation.
    ///
    /// Throws a `ProtonDriveSDKError` whose `type` is `SeekingNotSupportedException` if a block is unavailable or
    /// has an unexpected size, even in the middle of playback. Use a full download in that case.
    public func read(
        into buffer: UnsafeMutableRawBufferPointer,
        isolation: isolated (any Actor)? = #isolation
    ) async throws -> Int {
        // Convert the pointer on the caller's actor so only the address and length cross isolation.
        let bufferPointer = Int64(Int(bitPattern: buffer.baseAddress))
        return try await stream.read(bufferPointer: bufferPointer, bufferLength: Int32(clamping: buffer.count))
    }

    /// Closes the content and requests cancellation of any active read. Releases the native handle
    /// asynchronously once any active call finishes. Also runs on deinit.
    public func close() async {
        await stream.close()
    }
}

typealias CancelScheduler = @Sendable (@escaping @Sendable () async -> Void) -> Void

let scheduleCancelInTask: CancelScheduler = { cancel in
    Task { await cancel() }
}
