import Foundation
import CProtonDriveSDK

public enum ManagedMemory {
    /// Runs a full collection of the SDK's managed memory, process-wide, and waits for pending finalizers.
    ///
    /// Blocks the calling thread, and pauses every SDK thread, for the length of the collection. A call made
    /// while one runs waits for it instead of starting another. Call it once an operation has finished,
    /// never per block or per item.
    public static func collect() {
        collect_managed_memory()
    }
}
