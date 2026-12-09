import Foundation
import SwiftProtobuf

/// State of one duplicates lookup, shared by the two callbacks the SDK invokes: the result callback and the SHA-1 request callback.
///
/// The SDK waits for exactly one reply to each SHA-1 request, so every request is answered once, whatever happens:
/// with the digest, with the provider error, or with a cancellation error.
final class FindDuplicatesState: @unchecked Sendable {
    let sha1Provider: PhotoDuplicateSha1Provider
    let onResult: PhotoDuplicateResultCallback

    private let lock = NSLock()
    private var pendingSha1Tasks: [UUID: Task<Void, Never>] = [:]
    private var isCancelled = false

    init(sha1Provider: @escaping PhotoDuplicateSha1Provider, onResult: @escaping PhotoDuplicateResultCallback) {
        self.sha1Provider = sha1Provider
        self.onResult = onResult
    }

    deinit {
        CallbackHandleRegistry.shared.removeAll(ownedBy: self)
    }

    /// Asks the provider for the SHA-1 of the photo and replies to the SDK without blocking the SDK thread.
    func requestSha1(queryId: String, callbackPointer: Int) {
        let taskId = UUID()

        lock.lock()
        guard !isCancelled else {
            lock.unlock()
            SDKResponseHandler.sendCancellationErrorToSDK(message: "Duplicates lookup was cancelled", callbackPointer: callbackPointer)
            return
        }
        // The task cannot remove itself before it is stored: removal waits for the lock held here.
        pendingSha1Tasks[taskId] = Task {
            await self.replySha1(queryId: queryId, callbackPointer: callbackPointer)
            self.removePendingSha1Task(taskId)
        }
        lock.unlock()
    }

    /// Cancels the SHA-1 requests still running. Each one still sends its reply to the SDK.
    func cancelPendingSha1Requests() {
        lock.lock()
        isCancelled = true
        let tasks = Array(pendingSha1Tasks.values)
        lock.unlock()

        tasks.forEach { $0.cancel() }
    }

    private func removePendingSha1Task(_ taskId: UUID) {
        lock.lock()
        pendingSha1Tasks[taskId] = nil
        lock.unlock()
    }

    private func replySha1(queryId: String, callbackPointer: Int) async {
        do {
            let sha1 = try await sha1Provider(queryId)
            if Task.isCancelled {
                SDKResponseHandler.sendCancellationErrorToSDK(message: "SHA-1 request was cancelled", callbackPointer: callbackPointer)
                return
            }
            SDKResponseHandler.send(callbackPointer: callbackPointer, message: Google_Protobuf_BytesValue.with { $0.value = sha1 })
        } catch {
            if Task.isCancelled || error is CancellationError {
                SDKResponseHandler.sendCancellationErrorToSDK(message: "SHA-1 request was cancelled", callbackPointer: callbackPointer)
            } else {
                SDKResponseHandler.sendErrorToSDK(error, callbackPointer: callbackPointer)
            }
        }
    }
}

/// C callback matching `void generate_sha1(intptr_t bindings_handle, ByteArray request, intptr_t sdk_handle)`.
/// The request is the `query_id` of the photo. The reply is the 20-byte SHA-1 digest of its content, or an error.
let cGenerateSha1CallbackForFindDuplicates: CCallbackWithCallbackPointer = { stateHandle, byteArray, callbackPointer in
    typealias BoxType = BoxedCompletionBlock<Void, WeakReference<FindDuplicatesState>>

    guard let box: BoxType = CallbackHandleRegistry.shared.get(stateHandle),
          let state = box.state.value
    else {
        // The lookup is over, but the SDK still waits for a reply.
        SDKResponseHandler.sendInteropErrorToSDK(
            message: "cGenerateSha1CallbackForFindDuplicates state is unavailable",
            callbackPointer: callbackPointer,
            assert: false
        )
        return
    }

    let queryId = Google_Protobuf_StringValue(byteArray: byteArray).value
    state.requestSha1(queryId: queryId, callbackPointer: callbackPointer)
}
