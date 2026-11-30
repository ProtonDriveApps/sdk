using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Serialization;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;
using Proton.Sdk.Caching;

namespace Proton.Drive.Sdk.Caching;

/// <summary>
/// The cache of the Drive client.
/// </summary>
/// <param name="repository">The persistent repository, if any.</param>
internal sealed class DriveCache(ICacheRepository? repository = null) : IDriveCache
{
    private const int ObjectSchemaVersion = 1;
    private const int SerializationVersion = 1;

    private const string MainVolumeIdCacheKey = "volume:main:id";
    private const string PhotosVolumeIdCacheKey = "volume:photos:id";

    private const int MaxMemoryEntries = 1000;
    private const double MemoryEvictionRatio = 0.25;

    private static readonly string OwnValueFormatVersion = $"obj:{ObjectSchemaVersion}.ser:{SerializationVersion}";

    private readonly HybridMemoryCache _memoryCache = new(MaxMemoryEntries, MemoryEvictionRatio);

    private readonly Lazy<Task<ICacheRepository>>? _getCacheRepository = repository is not null
        ? new Lazy<Task<ICacheRepository>>(async () =>
        {
            // If this fails, the cache will remain unusable until the next app restart, which we can live with (for now?).
            await repository.EnsureValueFormatVersionAsync(ComposeValueFormatVersion(SecretsSerializer.FormatVersion), CancellationToken.None)
                .ConfigureAwait(false);
            return repository;
        })
        : null;

    public async ValueTask<VolumeId?> GetOrCreateMainVolumeIdAsync(Func<CancellationToken, ValueTask<VolumeId?>> factory, CancellationToken cancellationToken)
    {
        return await GetOrCreateNullableAsync(MainVolumeIdCacheKey, DriveCacheSerializerContext.Default.NullableVolumeId, factory, cancellationToken)
            .ConfigureAwait(false);
    }

    public ValueTask SetMainVolumeIdAsync(VolumeId? volumeId, CancellationToken cancellationToken)
    {
        return SetAsync(MainVolumeIdCacheKey, volumeId, DriveCacheSerializerContext.Default.NullableVolumeId, cancellationToken);
    }

    public ValueTask<VolumeId?> GetOrCreatePhotosVolumeIdAsync(Func<CancellationToken, ValueTask<VolumeId?>> factory, CancellationToken cancellationToken)
    {
        return GetOrCreateNullableAsync(PhotosVolumeIdCacheKey, DriveCacheSerializerContext.Default.NullableVolumeId, factory, cancellationToken);
    }

    public ValueTask SetPhotosVolumeIdAsync(VolumeId? volumeId, CancellationToken cancellationToken)
    {
        return SetAsync(PhotosVolumeIdCacheKey, volumeId, DriveCacheSerializerContext.Default.NullableVolumeId, cancellationToken);
    }

    public ValueTask<ShareSecrets> GetOrCreateShareAsync(
        ShareId shareId,
        Func<CancellationToken, ValueTask<ShareSecrets>> factory,
        CancellationToken cancellationToken)
    {
        var key = GetShareCacheKey(shareId);

        return _memoryCache.GetOrCreateAsync(
            key,
            async ct =>
            {
                var readSecrets = await TryReadShareFromRepositoryAsync(key, ct).ConfigureAwait(false);

                if (readSecrets is { } storedSecrets)
                {
                    return storedSecrets;
                }

                var createdSecrets = await factory.Invoke(ct).ConfigureAwait(false);

                await WriteBytesToRepositoryAsync(key, () => SecretsSerializer.Serialize(createdSecrets), ct).ConfigureAwait(false);

                return createdSecrets;
            },
            cancellationToken);
    }

    public ValueTask SetShareAsync(ShareId shareId, ShareSecrets secrets, CancellationToken cancellationToken)
    {
        var key = GetShareCacheKey(shareId);

        _memoryCache.Set(key, secrets);

        return WriteBytesToRepositoryAsync(key, () => SecretsSerializer.Serialize(secrets), cancellationToken);
    }

    public ValueTask RemoveShareAsync(ShareId shareId, CancellationToken cancellationToken)
    {
        return RemoveAsync(GetShareCacheKey(shareId), cancellationToken);
    }

    public async ValueTask<FileOrFolderSecrets?> TryGetNodeAsync(NodeUid nodeId, CancellationToken cancellationToken)
    {
        var key = GetNodeCacheKey(nodeId);

        if (_memoryCache.TryGet<FileOrFolderSecrets>(key, out var liveSecrets))
        {
            return liveSecrets;
        }

        var bytes = await TryReadBytesFromRepositoryAsync(key, cancellationToken).ConfigureAwait(false);

        if (bytes is null)
        {
            return null;
        }

        var secrets = SecretsSerializer.DeserializeNode(bytes);

        if (secrets is null)
        {
            // The stored entry is of no use: it is removed, so that the node is fetched again and the entry written again. Memory is left
            // alone, which holds nothing for it, or a live entry that something else just put there.
            await RemoveFromRepositoryAsync(key, cancellationToken).ConfigureAwait(false);

            return null;
        }

        _memoryCache.Set(key, secrets);

        return secrets;
    }

    public ValueTask SetNodeAsync(NodeUid nodeId, FileOrFolderSecrets secrets, CancellationToken cancellationToken)
    {
        var key = GetNodeCacheKey(nodeId);

        _memoryCache.Set(key, secrets);

        return WriteBytesToRepositoryAsync(key, () => SecretsSerializer.Serialize(secrets), cancellationToken);
    }

    public ValueTask RemoveNodeAsync(NodeUid nodeId, CancellationToken cancellationToken)
    {
        return RemoveAsync(GetNodeCacheKey(nodeId), cancellationToken);
    }

    public async ValueTask ClearAsync()
    {
        _memoryCache.Clear();

        if (_getCacheRepository is not null)
        {
            var repo = await _getCacheRepository.Value.ConfigureAwait(false);
            await repo.ClearAsync().ConfigureAwait(false);
        }
    }

    // Equal to the version of the secrets' serialized form, the value format version stays the one that earlier versions of the SDK
    // wrote, so that their caches remain valid. Otherwise it holds both, so that the persistent cache is discarded on an upgrade and on
    // a downgrade.
    internal static string ComposeValueFormatVersion(string secretsFormatVersion)
    {
        return string.Equals(secretsFormatVersion, OwnValueFormatVersion, StringComparison.Ordinal)
            ? OwnValueFormatVersion
            : $"{OwnValueFormatVersion}/secrets:{secretsFormatVersion}";
    }

    private static string GetShareCacheKey(ShareId shareId)
    {
        return $"share:{shareId}:key";
    }

    private static string GetNodeCacheKey(NodeUid nodeId)
    {
        return $"node:{nodeId}";
    }

    private ValueTask<T?> GetOrCreateNullableAsync<T>(
        string key,
        JsonTypeInfo<T?> typeInfo,
        Func<CancellationToken, ValueTask<T?>> factory,
        CancellationToken cancellationToken)
    {
        return GetOrCreateAsync(key, typeInfo, factory, Option<T?>.Some, cancellationToken);
    }

    private ValueTask<T> GetOrCreateAsync<T>(
        string key,
        JsonTypeInfo<T> typeInfo,
        Func<CancellationToken, ValueTask<T>> factory,
        Func<T?, Option<T>> convertToCacheHitOption,
        CancellationToken cancellationToken)
    {
        return _memoryCache.GetOrCreateAsync(
            key,
            async ct =>
            {
                var repositoryValueOrNone = await TryReadFromRepositoryAsync(key, typeInfo, convertToCacheHitOption, ct).ConfigureAwait(false);

                if (repositoryValueOrNone.TryGetValue(out var repositoryValue))
                {
                    return repositoryValue;
                }

                var value = await factory.Invoke(ct).ConfigureAwait(false);

                await WriteToRepositoryAsync(key, value, typeInfo, ct).ConfigureAwait(false);

                return value;
            },
            cancellationToken);
    }

    private ValueTask SetAsync<T>(string key, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        _memoryCache.Set(key, value);

        return WriteToRepositoryAsync(key, value, typeInfo, cancellationToken);
    }

    private async ValueTask<Option<T>> TryReadFromRepositoryAsync<T>(
        string key,
        JsonTypeInfo<T> typeInfo,
        Func<T?, Option<T>> convertToCacheHitOption,
        CancellationToken cancellationToken)
    {
        if (_getCacheRepository is null)
        {
            return Option<T>.None;
        }

        var repo = await _getCacheRepository.Value.ConfigureAwait(false);
        return await repo.TryGetDeserializedValueAsync(key, typeInfo, convertToCacheHitOption, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteToRepositoryAsync<T>(string key, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        await WriteBytesToRepositoryAsync(key, () => JsonSerializer.SerializeToUtf8Bytes(value, typeInfo), cancellationToken).ConfigureAwait(false);
    }

    // A stored share that cannot be read is removed, so that the share is decrypted again and the entry written again.
    private async ValueTask<ShareSecrets?> TryReadShareFromRepositoryAsync(string key, CancellationToken cancellationToken)
    {
        var bytes = await TryReadBytesFromRepositoryAsync(key, cancellationToken).ConfigureAwait(false);

        if (bytes is null)
        {
            return null;
        }

        var secrets = SecretsSerializer.DeserializeShare(bytes);

        if (secrets is null)
        {
            await RemoveFromRepositoryAsync(key, cancellationToken).ConfigureAwait(false);
        }

        return secrets;
    }

    private async ValueTask<byte[]?> TryReadBytesFromRepositoryAsync(string key, CancellationToken cancellationToken)
    {
        if (_getCacheRepository is null)
        {
            return null;
        }

        var repo = await _getCacheRepository.Value.ConfigureAwait(false);

        return await repo.TryGetAsync(key, cancellationToken).ConfigureAwait(false);
    }

    // The bytes are only produced when there is a repository to store them in.
    private async ValueTask WriteBytesToRepositoryAsync(string key, Func<byte[]> getBytes, CancellationToken cancellationToken)
    {
        if (_getCacheRepository is null)
        {
            return;
        }

        var repo = await _getCacheRepository.Value.ConfigureAwait(false);

        await repo.SetAsync(key, getBytes.Invoke(), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask RemoveAsync(string key, CancellationToken cancellationToken)
    {
        _memoryCache.Remove(key);

        await RemoveFromRepositoryAsync(key, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask RemoveFromRepositoryAsync(string key, CancellationToken cancellationToken)
    {
        if (_getCacheRepository is null)
        {
            return;
        }

        var repo = await _getCacheRepository.Value.ConfigureAwait(false);

        await repo.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
    }
}
