import Foundation
import SwiftProtobuf

/// The native calls on a seekable stream handle, behind a protocol so the stream logic can be tested without the SDK.
protocol SeekableStreamBridge: Sendable {
    func length(streamHandle: ObjectHandle) async throws -> Int64
    func seek(streamHandle: ObjectHandle, to position: Int64) async throws
    /// Returns once native code has finished accessing the buffer, including on cancellation.
    func read(
        streamHandle: ObjectHandle,
        bufferPointer: Int64,
        bufferLength: Int32,
        cancellationTokenSourceHandle: ObjectHandle
    ) async throws -> Int
    func free(streamHandle: ObjectHandle)
}

extension SeekableStreamBridge {
    func open(
        using call: CancellableNativeCall,
        makeCancellationSource: @escaping @Sendable () async throws -> any ReadCancellationSource,
        _ openStream: @Sendable (ObjectHandle) async throws -> ObjectHandle
    ) async throws -> SeekableContent {
        let streamHandle = try await call.run(openStream)
        if Task.isCancelled {
            free(streamHandle: streamHandle)
            throw CancellationError()
        }
        return SeekableContent(
            streamHandle: streamHandle,
            bridge: self,
            makeCancellationSource: makeCancellationSource
        )
    }
}

/// A cancellation token source used for one native call.
protocol ReadCancellationSource: Sendable {
    var handle: ObjectHandle { get }
    func cancel() async throws
    func free()
}

struct InteropCancellationSource: ReadCancellationSource {
    let source: CancellationTokenSource

    var handle: ObjectHandle { source.handle }

    func cancel() async throws {
        try await source.cancel()
    }

    func free() {
        source.free()
    }
}

struct InteropSeekableStreamBridge: SeekableStreamBridge {
    let logger: Logger?

    /// Opens a stream from a file downloader that `makeDownloader` gets, and frees the downloader once the stream is open:
    /// the stream does not use it.
    func openFromFileDownloader(
        cachedBlockCount: Int,
        _ makeDownloader: @escaping @Sendable (_ cancellationTokenSourceHandle: ObjectHandle) async throws -> ObjectHandle
    ) async throws -> SeekableContent {
        try SeekableContent.checkCachedBlockCount(cachedBlockCount)
        return try await open(makeDownloader: makeDownloader) { downloaderHandle, cancellationHandle in
            Proton_Drive_Sdk_FileDownloaderGetSeekableStreamRequest.with {
                $0.downloaderHandle = Int64(downloaderHandle)
                $0.cancellationTokenSourceHandle = Int64(cancellationHandle)
                $0.cachedBlockCount = Int32(cachedBlockCount)
            }
        } freeDownloaderRequest: { downloaderHandle in
            Proton_Drive_Sdk_FileDownloaderFreeRequest.with {
                $0.fileDownloaderHandle = Int64(downloaderHandle)
            }
        }
    }

    /// Opens a stream from a photos downloader that `makeDownloader` gets, and frees the downloader once the stream is open:
    /// the stream does not use it.
    func openFromPhotosDownloader(
        cachedBlockCount: Int,
        _ makeDownloader: @escaping @Sendable (_ cancellationTokenSourceHandle: ObjectHandle) async throws -> ObjectHandle
    ) async throws -> SeekableContent {
        try SeekableContent.checkCachedBlockCount(cachedBlockCount)
        return try await open(makeDownloader: makeDownloader) { downloaderHandle, cancellationHandle in
            Proton_Drive_Sdk_DrivePhotosClientGetSeekableStreamRequest.with {
                $0.downloaderHandle = Int64(downloaderHandle)
                $0.cancellationTokenSourceHandle = Int64(cancellationHandle)
                $0.cachedBlockCount = Int32(cachedBlockCount)
            }
        } freeDownloaderRequest: { downloaderHandle in
            Proton_Drive_Sdk_DrivePhotosClientDownloaderFreeRequest.with {
                $0.fileDownloaderHandle = Int64(downloaderHandle)
            }
        }
    }

    func length(streamHandle: ObjectHandle) async throws -> Int64 {
        let request = Proton_Drive_Sdk_SeekableStreamGetLengthRequest.with {
            $0.streamHandle = Int64(streamHandle)
        }
        return try await SDKRequestHandler.send(request, logger: logger)
    }

    func seek(streamHandle: ObjectHandle, to position: Int64) async throws {
        let request = Proton_Drive_Sdk_SeekableStreamSeekRequest.with {
            $0.streamHandle = Int64(streamHandle)
            $0.offset = position
            $0.origin = .begin
        }
        let _: Int64 = try await SDKRequestHandler.send(request, logger: logger)
    }

    func read(
        streamHandle: ObjectHandle,
        bufferPointer: Int64,
        bufferLength: Int32,
        cancellationTokenSourceHandle: ObjectHandle
    ) async throws -> Int {
        let request = Proton_Drive_Sdk_SeekableStreamReadRequest.with {
            $0.streamHandle = Int64(streamHandle)
            $0.bufferLength = bufferLength
            $0.cancellationTokenSourceHandle = Int64(cancellationTokenSourceHandle)
            $0.bufferPointer = bufferPointer
        }
        // The response callback confirms that native code has finished writing into the caller's memory.
        return try await SDKRequestHandler.send(request, logger: logger)
    }

    func free(streamHandle: ObjectHandle) {
        let request = Proton_Drive_Sdk_SeekableStreamFreeRequest.with {
            $0.streamHandle = Int64(streamHandle)
        }
        Task { [logger] in
            await Self.free(request, logger: logger)
        }
    }

    private func open<OpenRequest: Message, FreeRequest: Message>(
        makeDownloader: @escaping @Sendable (ObjectHandle) async throws -> ObjectHandle,
        openRequest: @escaping @Sendable (_ downloaderHandle: ObjectHandle, _ cancellationHandle: ObjectHandle) -> OpenRequest,
        freeDownloaderRequest: @escaping @Sendable (_ downloaderHandle: ObjectHandle) -> FreeRequest
    ) async throws -> SeekableContent {
        logger?.info("Opening a seekable stream", category: "SeekableContent")
        let logger = self.logger
        let source = InteropCancellationSource(source: try await CancellationTokenSource(logger: logger))
        return try await open(using: CancellableNativeCall(source: source), makeCancellationSource: {
            InteropCancellationSource(source: try await CancellationTokenSource(logger: logger))
        }) { cancellationHandle in
            let downloaderHandle = try await makeDownloader(cancellationHandle)
            do {
                let streamHandle: ObjectHandle = try await SDKRequestHandler.send(
                    openRequest(downloaderHandle, cancellationHandle),
                    logger: logger
                )
                await Self.free(freeDownloaderRequest(downloaderHandle), logger: logger)
                return streamHandle
            } catch {
                await Self.free(freeDownloaderRequest(downloaderHandle), logger: logger)
                throw error
            }
        }
    }

    private static func free(_ request: some Message, logger: Logger?) async {
        do {
            try await SDKRequestHandler.send(request, logger: logger) as Void
        } catch {
            logger?.error("\(type(of: request).protoMessageName) failed: \(error)", category: "SeekableContent")
        }
    }
}
