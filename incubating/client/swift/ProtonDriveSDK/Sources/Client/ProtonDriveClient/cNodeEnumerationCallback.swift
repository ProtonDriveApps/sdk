import Foundation

final class NodeEnumerationCallbackWrapper: Sendable {
    let callback: NodeCallback

    init(callback: @escaping NodeCallback) {
        self.callback = callback
    }

    deinit {
        CallbackHandleRegistry.shared.removeAll(ownedBy: self)
    }
}

let cNodeEnumerationCallback: CCallback = { stateHandle, byteArray in
    typealias BoxType = BoxedCompletionBlock<Void, WeakReference<NodeEnumerationCallbackWrapper>>

    guard let box: BoxType = CallbackHandleRegistry.shared.get(stateHandle) else {
        return
    }
    let weakWrapper = box.state

    let protoResult = Proton_Drive_Sdk_IdentifiedNodeResult(byteArray: byteArray)
    if let nodeResult = IdentifiedResult<SDKNodeUid, DriveNode>(sdkIdentifiedNodeResult: protoResult) {
        weakWrapper.value?.callback(.success(nodeResult))
    } else {
        let message = "Invalid node UID in node result: \(protoResult.nodeUid)"
        weakWrapper.value?.callback(.failure(ProtonDriveSDKError(interopError: .wrongSDKResponse(message: message))))
    }
}
