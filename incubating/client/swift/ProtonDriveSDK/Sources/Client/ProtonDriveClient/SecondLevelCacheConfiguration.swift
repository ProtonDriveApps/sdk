import Foundation

/// What a client needs to use a second-level cache, read when an entry is not in its in-memory first-level cache: the path of an
/// SQLite file, in which the SDK encrypts the secrets it stores with the key.
public struct SecondLevelCacheConfiguration: Sendable {
    public let cachePath: String
    /// The key that encrypts the secrets entries. It cannot be empty. Every client that shares a cache file must be given the same key.
    /// Keep the key for as long as the cache file: a file reopened with another key is discarded.
    public let secretsEncryptionKey: Data

    public init(cachePath: String, secretsEncryptionKey: Data) {
        self.cachePath = cachePath
        self.secretsEncryptionKey = secretsEncryptionKey
    }
}
