using Proton.Sdk.Caching;

namespace Proton.Drive.Sdk;

/// <summary>
/// What a client needs to use a second-level cache: the repository it reads when an entry is not in its in-memory first-level cache, and
/// the key with which it encrypts the secrets entries (share and node keys) it stores there, so that the repository never sees them in clear.
/// </summary>
/// <param name="Repository">The repository in which the client stores its entries.</param>
/// <param name="SecretsEncryptionKey">
/// The key that encrypts the secrets entries. It cannot be empty. Every client that shares a repository must be given the same key, and a
/// repository that was written with another key is discarded, so the key must be kept for as long as the repository's content. The client
/// keeps its own copy of the key.
/// </param>
public sealed record SecondLevelCacheConfiguration(ICacheRepository Repository, ReadOnlyMemory<byte> SecretsEncryptionKey);
