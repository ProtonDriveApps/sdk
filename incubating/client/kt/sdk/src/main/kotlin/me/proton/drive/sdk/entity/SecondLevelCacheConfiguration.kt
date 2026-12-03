package me.proton.drive.sdk.entity

/**
 * What a client needs to use a second-level cache, read when an entry is not in its in-memory first-level cache: the path of an
 * SQLite file, in which the SDK encrypts the secrets it stores with the key.
 *
 * @property cachePath the path of the SQLite file.
 * @property secretsEncryptionKey the key that encrypts the secrets entries. It must not be empty. Every client that shares a cache file
 * must be given the same key, and kept for as long as the cache file: a file reopened with another key is discarded.
 */
data class SecondLevelCacheConfiguration(
    val cachePath: String,
    val secretsEncryptionKey: ByteArray,
)
