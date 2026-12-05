import Foundation
import CProtonDriveSDK
import SwiftProtobuf

/// Sends requests to SDK and handles responses
enum SDKRequestHandler {

    // MARK: - Simple requests (without state)

    /// Async/await API for request without state for types with the generics documented via InteropRequest protocol.
    // TODO(SDK): document generics (message and return types) via InteropRequest for all calls.
    static func sendInteropRequest<T: Message & InteropRequest>(
        _ request: T,
        logger: Logger?
    ) async throws -> T.CallResultType
    where T.StateType == Void {
        try await send(request, logger: logger)
    }

    /// Async/await API for requests without state
    static func send<T: Message, U: Sendable>(
        _ request: T,
        logger: Logger?
    ) async throws -> U {
        try await send(request, state: (), logger: logger)
    }

    /// Completion block API for requests without state
    static func send<T: Message, U>(
        _ request: T,
        logger: Logger?,
        scope: CallbackScope = .operation,
        owner: AnyObject? = nil,
        completionBlock: @escaping (Result<U, Error>) -> Void
    ) {
        send(request, state: (), logger: logger, scope: scope, owner: owner, completionBlock: completionBlock)
    }

    // MARK: - Requests with additional state

    /// Async/await API for request with state for types with the generics documented via InteropRequest protocol.
    static func sendInteropRequest<T: Message & InteropRequest & Sendable>(
        _ request: T,
        state: T.StateType,
        scope: CallbackScope = .operation,
        owner: AnyObject? = nil,
        logger: Logger?
    ) async throws -> T.CallResultType {
        try await send(request, state: state, scope: scope, owner: owner, logger: logger)
    }

    /// Async/await API for requests with state
    static func send<T: Message, U: Sendable, V>(
        _ request: T,
        state: V,
        scope: CallbackScope = .operation,
        owner: AnyObject? = nil,
        logger: Logger?
    ) async throws -> U {
        try await withCheckedThrowingContinuation { continuation in
            send(request, state: state, logger: logger, scope: scope, owner: owner) { (result: Result<U, Error>) in
                switch result {
                case .success(let response):
                    continuation.resume(returning: response)
                case .failure(let error):
                    continuation.resume(throwing: error)
                }
            }
        }
    }

    /// Completion block API for requests with state
    static func send<T: Message, U, V>(
        _ request: T,
        state: V,
        logger: Logger?,
        scope: CallbackScope = .operation,
        owner: AnyObject? = nil,
        completionBlock: @escaping (Result<U, Error>) -> Void
    ) {
        do {
            // Put the request in an envelope
            let envelopedRequestData = try request.packIntoRequest().serializedData()
            logger?.trace("Sending SDK message with state: \(T.protoMessageName) - \(request)", category: "SDKRequestHandler")

            let requestArray = ByteArray(data: envelopedRequestData)
            defer {
                logger?.trace("deferred deallocate of requestData", category: "SDKRequestHandler")
                requestArray.deallocate()
            }

            logger?.trace("Sending Drive SDK request ", category: "SDKRequestHandler")

            // Switch to InteropTypes.BoxedStateType once we use it for all requests
            let boxedState = BoxedCompletionBlock(completionBlock, state: state)
            let registryId = CallbackHandleRegistry.shared.register(boxedState, scope: scope, owner: owner)
            // The native SDK treats this handle as opaque and returns it unchanged to every callback.
            proton_drive_sdk_handle_request(requestArray, registryId, sdkResponseCallbackWithState)
        } catch {
            completionBlock(.failure(error))
        }
    }
}

/// C-compatible callback function for SDK responses.
let sdkResponseCallbackWithState: CCallback = { stateHandle, responseArray in

    guard let rawBox = CallbackHandleRegistry.shared.resolveResponse(stateHandle) else { return }

    guard let box = rawBox as? any Resumable else {
        assertionFailure("If the callback state is not Resumable, we cannot get the continuation")
        return
    }

    do {
        let response: Proton_Drive_Sdk_Response
        do {
            response = try Proton_Drive_Sdk_Response(serializedBytes: Data(byteArray: responseArray))
        } catch {
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Could not decode the SDK response: \(error)"))
        }

        switch response.result {
        case nil: // empty response: no result, or no node for a request whose result is optional
            switch box {
            case let voidBox as any Resumable<Void>:
                voidBox.resume()
            case let optionalNodeBox as any Resumable<Proton_Drive_Sdk_Node?>:
                optionalNodeBox.resume(returning: nil)
            default:
                let expected = "Resumable<Void> or Resumable<Proton_Drive_Sdk_Node?>"
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received an empty response. Expected \(expected), got \(type(of: box))"))
            }

        case .value(let value) where value.isA(Google_Protobuf_Empty.self):
            guard let voidResultBox = box as? any Resumable<Void> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Void>, we got \(type(of: box))"))
            }
            voidResultBox.resume(returning: ())

        case .value(let value) where value.isA(Google_Protobuf_BoolValue.self):
            let unpackedValue = try Google_Protobuf_BoolValue(unpackingAny: value)
            guard let boolResultBox = box as? any Resumable<Bool> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Bool>, we got \(type(of: box))"))
            }
            boolResultBox.resume(returning: unpackedValue.value)

        case .value(let value) where value.isA(Google_Protobuf_Int64Value.self):
            let unpackedValue = try Google_Protobuf_Int64Value(unpackingAny: value).value
            switch box {
            case let int64Box as any Resumable<Int64>:
                int64Box.resume(returning: unpackedValue)
            case let intBox as any Resumable<Int>:
                intBox.resume(returning: Int(unpackedValue))
            default:
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Google_Protobuf_Int64Value>, we got \(type(of: box))"))
            }

        case .value(let value) where value.isA(Google_Protobuf_Int32Value.self):
            let unpackedValue = try Google_Protobuf_Int32Value(unpackingAny: value).value
            switch box {
            case let int32Box as any Resumable<Int32>:
                int32Box.resume(returning: unpackedValue)
            case let intBox as any Resumable<Int>:
                intBox.resume(returning: Int(unpackedValue))
            default:
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Google_Protobuf_Int32Value>, we got \(type(of: box))"))
            }

        case .value(let value) where value.isA(Google_Protobuf_UInt32Value.self):
            let unpackedValue = try Google_Protobuf_UInt32Value(unpackingAny: value).value
            switch box {
            case let uint32Box as any Resumable<UInt32>:
                uint32Box.resume(returning: unpackedValue)
            case let uintBox as any Resumable<UInt>:
                uintBox.resume(returning: UInt(unpackedValue))
            default:
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Google_Protobuf_UInt32Value>, we got \(type(of: box))"))
            }

        case .value(let value) where value.isA(Proton_Drive_Sdk_UploadResult.self):
            let unpackedValue = try Proton_Drive_Sdk_UploadResult(unpackingAny: value)
            guard let uploadResultBox = box as? any Resumable<Proton_Drive_Sdk_UploadResult> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Proton_Drive_Sdk_UploadResult>, we got \(type(of: box))"))
            }
            uploadResultBox.resume(returning: unpackedValue)

        case .value(let value) where value.isA(Google_Protobuf_StringValue.self):
            let unpackedValue = try Google_Protobuf_StringValue(unpackingAny: value)
            guard let stringResultBox = box as? any Resumable<String> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<String>, we got \(type(of: box))"))
            }
            stringResultBox.resume(returning: unpackedValue.value)

        case .value(let value) where value.isA(Google_Protobuf_ListValue.self):
            let unpackedValue = try Google_Protobuf_ListValue(unpackingAny: value)
            guard let stringListBox = box as? any Resumable<[String]> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<[String]>, we got \(type(of: box))"))
            }
            let strings: [String] = unpackedValue.values.compactMap { protoValue in
                guard case .stringValue(let string) = protoValue.kind else { return nil }
                return string
            }
            stringListBox.resume(returning: strings)

        case .value(let value) where value.isA(Proton_Drive_Sdk_RevisionThumbnailList.self):
            let unpackedValue = try Proton_Drive_Sdk_RevisionThumbnailList(unpackingAny: value)
            guard let uploadResultBox = box as? any Resumable<Proton_Drive_Sdk_RevisionThumbnailList> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Proton_Drive_Sdk_RevisionThumbnailList>, we got \(type(of: box))"))
            }
            uploadResultBox.resume(returning: unpackedValue)

        case .value(let value) where value.isA(Proton_Drive_Sdk_Node.self):
            let unpackedValue = try Proton_Drive_Sdk_Node(unpackingAny: value)
            switch box {
            case let nodeBox as any Resumable<Proton_Drive_Sdk_Node>:
                nodeBox.resume(returning: unpackedValue)
            case let optionalNodeBox as any Resumable<Proton_Drive_Sdk_Node?>:
                optionalNodeBox.resume(returning: unpackedValue)
            default:
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Proton_Drive_Sdk_Node>, we got \(type(of: box))"))
            }

        case .value(let value) where value.isA(Proton_Drive_Sdk_Device.self):
            let unpackedValue = try Proton_Drive_Sdk_Device(unpackingAny: value)
            guard let deviceBox = box as? any Resumable<Proton_Drive_Sdk_Device> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Proton_Drive_Sdk_Device>, we got \(type(of: box))"))
            }
            deviceBox.resume(returning: unpackedValue)

        case .value(let value) where value.isA(Proton_Drive_Sdk_NodeResultListResponse.self):
            let unpackedValue = try Proton_Drive_Sdk_NodeResultListResponse(unpackingAny: value)
            guard let uploadResultBox = box as? any Resumable<Proton_Drive_Sdk_NodeResultListResponse> else {
                throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Received unexpected state in the response. We expected Resumable<Proton_Drive_Sdk_NodeResultListResponse>, we got \(type(of: box))"))
            }
            uploadResultBox.resume(returning: unpackedValue)

        case .value: // unknown value type
            throw ProtonDriveSDKError(interopError: .wrongSDKResponse(message: "Unknown SDK call response value type"))

        case .error(let error):
            throw ProtonDriveSDKError(protoError: error)
        }

    } catch {
        box.resume(throwing: error)
    }
}
