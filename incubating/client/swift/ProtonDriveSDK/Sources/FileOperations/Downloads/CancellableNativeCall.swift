import Foundation

/// One native call with its own cancellation source, which cancelling the calling task cancels.
/// Cancelling and finishing exclude each other, so the source is never cancelled after the call has freed it.
actor CancellableNativeCall {
    private let source: any ReadCancellationSource
    private let scheduleCancel: CancelScheduler
    private var isFinished = false
    private var cancelling: Task<Void, Never>?

    init(source: any ReadCancellationSource, scheduleCancel: @escaping CancelScheduler = scheduleCancelInTask) {
        self.source = source
        self.scheduleCancel = scheduleCancel
    }

    nonisolated func run<T: Sendable>(_ body: @Sendable (ObjectHandle) async throws -> T) async throws -> T {
        let result: Result<T, any Error>
        do {
            let value = try await withTaskCancellationHandler {
                try await body(source.handle)
            } onCancel: {
                scheduleCancel { await self.cancel() }
            }
            result = .success(value)
        } catch {
            result = .failure(error)
        }
        await finish()
        source.free()
        return try result.get()
    }

    func cancel() async {
        guard !isFinished, cancelling == nil else { return }
        let source = self.source
        let task = Task<Void, Never> { try? await source.cancel() }
        cancelling = task
        await task.value
    }

    private func finish() async {
        isFinished = true
        await cancelling?.value
    }
}
