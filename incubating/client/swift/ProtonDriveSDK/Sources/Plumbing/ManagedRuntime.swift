import Foundation
import CProtonDriveSDK

public enum ManagedRuntime {
    /// Sets the SDK thread pool's maximum to `maxThreads`, lowering the minimum to it if needed, process-wide; call it once, before creating the first client.
    /// - Returns: `false` for a value below 1 or one the runtime rejects.
    public static func limitThreadPool(maxThreads: Int32) -> Bool {
        limit_managed_thread_pool(maxThreads)
    }
}
