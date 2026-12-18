import Foundation

/// Owns the native stream handle: serializes the calls and frees the handle once, by whoever lets go of it last.
actor SeekableStream {
    private let handle: ObjectHandle
    private let bridge: any SeekableStreamBridge
    private let makeCancellationSource: @Sendable () async throws -> any ReadCancellationSource
    private let scheduleCancel: CancelScheduler

    private var isBusy = false
    private var waiters = WaiterQueue()
    private var nextWaiterID: UInt64 = 0
    private var isClosed = false
    private var isFreed = false
    private var cachedLength: Int64?
    private var inFlightRead: CancellableNativeCall?
    private var position: Int64 = 0
    private var positionNeedsRestore = false

    init(
        handle: ObjectHandle,
        bridge: any SeekableStreamBridge,
        makeCancellationSource: @escaping @Sendable () async throws -> any ReadCancellationSource,
        scheduleCancel: @escaping CancelScheduler
    ) {
        self.handle = handle
        self.bridge = bridge
        self.makeCancellationSource = makeCancellationSource
        self.scheduleCancel = scheduleCancel
    }

    func length() async throws -> Int64 {
        try checkOpen()
        if let cachedLength { return cachedLength }
        return try await exclusive {
            if let cachedLength { return cachedLength }
            let length = try await bridge.length(streamHandle: handle)
            cachedLength = length
            return length
        }
    }

    func seek(to position: Int64) async throws {
        try await exclusive {
            try await bridge.seek(streamHandle: handle, to: position)
            self.position = position
            positionNeedsRestore = false
        }
    }

    func read(bufferPointer: Int64, bufferLength: Int32) async throws -> Int {
        try await exclusive {
            guard bufferLength > 0 else { return 0 }
            if positionNeedsRestore {
                try await bridge.seek(streamHandle: handle, to: position)
                positionNeedsRestore = false
                try checkOpen()
                try Task.checkCancellation()
            }
            let source = try await makeCancellationSource()
            guard !isClosed, !Task.isCancelled else {
                source.free()
                try checkOpen()
                throw CancellationError()
            }
            let call = CancellableNativeCall(source: source, scheduleCancel: scheduleCancel)
            inFlightRead = call
            defer { inFlightRead = nil }
            let handle = self.handle
            let bridge = self.bridge
            // Native code can move the position before a cancelled task observes the response.
            positionNeedsRestore = true
            let bytesRead = try await call.run { cancellationHandle in
                try await bridge.read(
                    streamHandle: handle,
                    bufferPointer: bufferPointer,
                    bufferLength: bufferLength,
                    cancellationTokenSourceHandle: cancellationHandle
                )
            }
            try Task.checkCancellation()
            position += Int64(bytesRead)
            positionNeedsRestore = false
            return bytesRead
        }
    }

    /// Calls queued behind the one holding the lock, for tests.
    var waitingCallCount: Int { waiters.count }

    func close() {
        guard !isClosed else { return }
        isClosed = true
        while let waiter = waiters.popFirst() {
            waiter.resume(throwing: ProtonDriveSDKError.seekableContent(.disposed, "The seekable content is closed"))
        }
        if let inFlightRead {
            scheduleCancel { await inFlightRead.cancel() }
        }
        if !isBusy {
            freeOnce()
        }
    }

    private func exclusive<T: Sendable>(_ body: () async throws -> T) async throws -> T {
        try await acquire()
        do {
            let value = try await body()
            release()
            return value
        } catch {
            release()
            throw error
        }
    }

    private func acquire() async throws {
        try checkOpen()
        if isBusy {
            // A released lock is handed over to the first waiter, which keeps it busy.
            let id = nextWaiterID
            nextWaiterID &+= 1
            try await withTaskCancellationHandler {
                try await waitForTurn(id)
            } onCancel: {
                Task { await self.cancelWaiter(id) }
            }
        } else {
            isBusy = true
        }
        do {
            try checkOpen()
            try Task.checkCancellation()
        } catch {
            release()
            throw error
        }
    }

    private func waitForTurn(_ id: UInt64) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, any Error>) in
            if Task.isCancelled {
                continuation.resume(throwing: CancellationError())
            } else {
                waiters.append(continuation, id: id)
            }
        }
    }

    private func cancelWaiter(_ id: UInt64) {
        waiters.remove(id)?.resume(throwing: CancellationError())
    }

    private func release() {
        if let waiter = waiters.popFirst() {
            waiter.resume()
            return
        }
        isBusy = false
        if isClosed {
            freeOnce()
        }
    }

    private func freeOnce() {
        guard !isFreed else { return }
        isFreed = true
        bridge.free(streamHandle: handle)
    }

    private func checkOpen() throws {
        guard !isClosed else {
            throw ProtonDriveSDKError.seekableContent(.disposed, "The seekable content is closed")
        }
    }

    /// Links waiter IDs in arrival order for constant-time handoff and cancellation.
    private struct WaiterQueue {
        private struct Entry {
            let continuation: CheckedContinuation<Void, any Error>
            var previous: UInt64?
            var next: UInt64?
        }

        private var entries: [UInt64: Entry] = [:]
        private var first: UInt64?
        private var last: UInt64?

        var count: Int { entries.count }

        mutating func append(_ continuation: CheckedContinuation<Void, any Error>, id: UInt64) {
            entries[id] = Entry(continuation: continuation, previous: last)
            if let last {
                entries[last]?.next = id
            } else {
                first = id
            }
            last = id
        }

        mutating func popFirst() -> CheckedContinuation<Void, any Error>? {
            guard let first else { return nil }
            return remove(first)
        }

        mutating func remove(_ id: UInt64) -> CheckedContinuation<Void, any Error>? {
            guard let entry = entries.removeValue(forKey: id) else { return nil }
            if let previous = entry.previous {
                entries[previous]?.next = entry.next
            } else {
                first = entry.next
            }
            if let next = entry.next {
                entries[next]?.previous = entry.previous
            } else {
                last = entry.previous
            }
            return entry.continuation
        }
    }
}
