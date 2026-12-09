import Foundation

/// C callback receiving one `PhotoDuplicateResult` per queried photo.
let cPhotoDuplicateResultCallback: CCallback = { stateHandle, byteArray in
    typealias BoxType = BoxedCompletionBlock<Void, WeakReference<FindDuplicatesState>>

    guard let box: BoxType = CallbackHandleRegistry.shared.get(stateHandle) else {
        return
    }

    let protoResult = Proton_Drive_Sdk_PhotoDuplicateResult(byteArray: byteArray)
    box.state.value?.onResult(PhotoDuplicateResult(sdkResult: protoResult))
}
