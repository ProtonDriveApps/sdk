import Foundation

public struct ProtonDriveClientConfiguration: Sendable {
    #if os(iOS)
    @usableFromInline static let defaultHttpTransportBufferSize = 64 * 1024
    #else
    @usableFromInline static let defaultHttpTransportBufferSize = 4 * 1024 * 1024
    #endif
    
    public static let defaultBoundStreamsCreator: @Sendable () throws -> (InputStream, OutputStream, Int) = {
        let bufferSize = defaultHttpTransportBufferSize
        var inputOrNil: InputStream? = nil
        var outputOrNil: OutputStream? = nil
        Stream.getBoundStreams(withBufferSize: bufferSize,
                               inputStream: &inputOrNil,
                               outputStream: &outputOrNil)
        guard let input = inputOrNil, let output = outputOrNil else {
            throw ProtonDriveSDKError(interopError: .wrongResult(message: "Cannot make stream"))
        }
        return (input, output, bufferSize)
    }
    
    @usableFromInline static let defaultDownloadStreamCreator: @Sendable (URLSession.AsyncBytes) -> AnyAsyncSequence<UInt8> = AnyAsyncSequence.init
    
    let baseURL: String
    let clientUID: String
    let httpTransferBufferSize: Int // Used for establishing buffer for http streams
    
    let httpApiCallsTimeout: Int32?
    let httpStorageCallsTimeout: Int32?

    let blockTransferParallelism: Int32?
    
    let downloadOperationalResilience: OperationalResilience
    let uploadOperationalResilience: OperationalResilience
    
    let firstLevelCacheMaxEntryCount: Int32?
    let secondLevelCache: SecondLevelCacheConfiguration?
    let searchIndexPath: String?

    let boundStreamsCreator: @Sendable () throws -> (InputStream, OutputStream, Int)
    let downloadStreamCreator: @Sendable (URLSession.AsyncBytes) -> AnyAsyncSequence<UInt8>

    public init(
        baseURL: String,
        clientUID: String,
        httpTransferBufferSize: Int = defaultHttpTransportBufferSize,
        httpApiCallsTimeout: Int32? = nil, // if not set, default value from SDK is used
        httpStorageCallsTimeout: Int32? = nil, // if not set, default value from SDK is used
        downloadOperationalResilience: OperationalResilience = BasicOperationalResilience.default,
        uploadOperationalResilience: OperationalResilience = BasicOperationalResilience.default,
        boundStreamsCreator: @Sendable @escaping () throws -> (InputStream, OutputStream, Int) = defaultBoundStreamsCreator,
        downloadStreamCreator: @Sendable @escaping (URLSession.AsyncBytes) -> AnyAsyncSequence<UInt8> = defaultDownloadStreamCreator,
        firstLevelCacheMaxEntryCount: Int32? = nil, // entries kept in the in-memory cache of the Drive client; must be at least 1; if not set, the SDK default (1000) is used; not used by the Photos client
        secondLevelCache: SecondLevelCacheConfiguration? = nil, // if not set, nothing is stored outside memory
        searchIndexPath: String? = nil, // if not set, the search index is kept in memory; used only by builds with search
        blockTransferParallelism: Int32? = nil // blocks transferred at once by the upload and download queues; must be at least 1; if not set, the SDK default (6) is used
    ) {
        precondition(blockTransferParallelism.map { $0 >= 1 } ?? true, "blockTransferParallelism must be at least 1")
        precondition(firstLevelCacheMaxEntryCount.map { $0 >= 1 } ?? true, "firstLevelCacheMaxEntryCount must be at least 1")
        self.baseURL = baseURL
        self.clientUID = clientUID
        self.httpTransferBufferSize = httpTransferBufferSize
        self.httpApiCallsTimeout = httpApiCallsTimeout
        self.httpStorageCallsTimeout = httpStorageCallsTimeout
        self.downloadOperationalResilience = downloadOperationalResilience
        self.uploadOperationalResilience = uploadOperationalResilience
        self.boundStreamsCreator = boundStreamsCreator
        self.downloadStreamCreator = downloadStreamCreator
        self.firstLevelCacheMaxEntryCount = firstLevelCacheMaxEntryCount
        self.secondLevelCache = secondLevelCache
        self.searchIndexPath = searchIndexPath
        self.blockTransferParallelism = blockTransferParallelism
    }
}

extension Proton_Drive_Sdk_ProtonDriveClientOptions {
    init(configuration: ProtonDriveClientConfiguration) {
        self.init()
        uid = configuration.clientUID
        if let httpApiCallsTimeout = configuration.httpApiCallsTimeout {
            apiCallTimeout = httpApiCallsTimeout
        }
        if let httpStorageCallsTimeout = configuration.httpStorageCallsTimeout {
            storageCallTimeout = httpStorageCallsTimeout
        }
        if let blockTransferParallelism = configuration.blockTransferParallelism {
            self.blockTransferParallelism = blockTransferParallelism
        }
        if let firstLevelCacheMaxEntryCount = configuration.firstLevelCacheMaxEntryCount {
            self.firstLevelCacheMaxEntryCount = firstLevelCacheMaxEntryCount
        }
    }
}
