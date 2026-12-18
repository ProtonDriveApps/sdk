import Foundation

extension ProtonDriveSDKError {
    enum SeekableContentErrorType: String {
        case argumentOutOfRange = "ArgumentOutOfRangeException"
        case disposed = "ObjectDisposedException"
    }

    /// Named like the error the C# core gives for the same misuse.
    static func seekableContent(_ type: SeekableContentErrorType, _ message: String) -> ProtonDriveSDKError {
        ProtonDriveSDKError(protoError: Proton_Drive_Sdk_Error.with {
            $0.type = type.rawValue
            $0.message = message
            $0.domain = .undefined
        })
    }
}
