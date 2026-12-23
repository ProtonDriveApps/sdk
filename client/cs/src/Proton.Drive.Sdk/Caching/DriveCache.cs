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
/// <param name="repository">The repository of the second-level cache, if any.</param>
/// <param name="secretsExporter">Exports the secrets entries, protected under their entry key, before the repository sees them.</param>
/// <param name="maxMemoryEntryCount">The maximum number of entries kept in memory.</param>
internal sealed class DriveCache(ICacheRepository? repository, SecretsExporter secretsExporter, int maxMemoryEntryCount = DriveCache.DefaultMaxMemoryEntryCount)
    : IDriveCache
{
    public const int DefaultMaxMemoryEntryCount = 1000;

    private const int ObjectSchemaVersion = 1;
    private const int SerializationVersion = 1;

    private const string MainVolumeIdCacheKey = "volume:main:id";
    private const string PhotosVolumeIdCacheKey = "volume:photos:id";

    private const double MemoryEvictionRatio = 0.25;

    private static readonly string OwnValueFormatVersion = $"obj:{ObjectSchemaVersion}.ser:{SerializationVersion}";

    private readonly HybridMemoryCache _memoryCache = new(maxMemoryEntryCount, MemoryEvictionRatio);

    private readonly Lazy<Task<ICacheRepository>>? _getCacheRepository = repository is not null
        ? CreateGetCacheRepository(repository, ComposeValueFormatVersion(SecretsExporter.ExportFormatVersion, secretsExporter.ProtectorFormatVersion))
        : null;

    private delegate ReadOnlyMemory<byte> SecretsEntryExporter<in TSecrets>(SecretsExporter exporter, ReadOnlySpan<char> label, TSecrets secrets);

    private delegate Result<TSecrets, SecretsImportError> SecretsEntryImporter<TSecrets>(
        SecretsExporter exporter,
        ReadOnlySpan<char> label,
        ReadOnlyMemory<byte> bytes);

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
                var readSecrets = await TryReadSecretsFromRepositoryAsync(
                    key,
                    static (exporter, label, bytes) => exporter.ImportShare(label, bytes),
                    ct).ConfigureAwait(false);

                if (readSecrets.TryGetValue(out var storedSecrets))
                {
                    return storedSecrets;
                }

                var createdSecrets = await factory.Invoke(ct).ConfigureAwait(false);

                await WriteSecretsToRepositoryAsync(
                    key,
                    createdSecrets,
                    static (exporter, label, entrySecrets) => exporter.Export(label, entrySecrets),
                    ct).ConfigureAwait(false);

                return createdSecrets;
            },
            cancellationToken);
    }

    public ValueTask SetShareAsync(ShareId shareId, ShareSecrets secrets, CancellationToken cancellationToken)
    {
        var key = GetShareCacheKey(shareId);

        _memoryCache.Set(key, secrets);

        return WriteSecretsToRepositoryAsync(
            key,
            secrets,
            static (exporter, label, entrySecrets) => exporter.Export(label, entrySecrets),
            cancellationToken);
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

        var storedSecrets = await TryReadSecretsFromRepositoryAsync(
                key,
                static (exporter, label, bytes) => exporter.ImportNode(label, bytes),
                cancellationToken).ConfigureAwait(false);

        if (storedSecrets.TryGetValue(out var secrets))
        {
            _memoryCache.Set(key, secrets);
        }

        return secrets;
    }

    public ValueTask SetNodeAsync(NodeUid nodeId, FileOrFolderSecrets secrets, CancellationToken cancellationToken)
    {
        var key = GetNodeCacheKey(nodeId);

        _memoryCache.Set(key, secrets);

        return WriteSecretsToRepositoryAsync(
            key,
            secrets,
            static (exporter, label, entrySecrets) => exporter.Export(label, entrySecrets),
            cancellationToken);
    }

    public ValueTask RemoveNodeAsync(NodeUid nodeId, CancellationToken cancellationToken)
    {
        return RemoveAsync(GetNodeCacheKey(nodeId), cancellationToken);
    }

    public async ValueTask<OwnedBy?> TryGetVolumeOwnerAsync(VolumeId volumeId, CancellationToken cancellationToken)
    {
        var key = GetVolumeOwnerCacheKey(volumeId);

        if (_memoryCache.TryGet<OwnedBy>(key, out var liveOwner))
        {
            return liveOwner;
        }

        var storedOwnerOrNone = await TryReadValueFromRepositoryAsync(
            key,
            DriveCacheSerializerContext.Default.OwnedBy,
            static value => value is null ? Option<OwnedBy>.None : Option<OwnedBy>.Some(value),
            cancellationToken).ConfigureAwait(false);

        if (storedOwnerOrNone.TryGetValue(out var storedOwner))
        {
            _memoryCache.Set(key, storedOwner);
        }

        return storedOwner;
    }

    public ValueTask SetVolumeOwnerAsync(VolumeId volumeId, OwnedBy owner, CancellationToken cancellationToken)
    {
        var key = GetVolumeOwnerCacheKey(volumeId);

        if (_memoryCache.TryGet<OwnedBy>(key, out var liveOwner) && liveOwner == owner)
        {
            return ValueTask.CompletedTask;
        }

        return SetAsync(key, owner, DriveCacheSerializerContext.Default.OwnedBy, cancellationToken);
    }

    public async ValueTask ClearAsync()
    {
        _memoryCache.Clear();

        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is not null)
        {
            await repo.ClearAsync().ConfigureAwait(false);
        }
    }

    // The cache's own token, then the export format token of the secrets exporter if it has one, then its protector token: the second-level
    // cache is discarded on an upgrade and on a downgrade when the version differs, and kept when it does not.
    internal static string ComposeValueFormatVersion(string? exportFormatVersion, string protectorFormatVersion)
    {
        var secretsComposedFormatVersion = exportFormatVersion is null
            ? OwnValueFormatVersion
            : $"{OwnValueFormatVersion}/secrets:{exportFormatVersion}";

        return $"{secretsComposedFormatVersion}.{protectorFormatVersion}";
    }

    // If this fails, the cache will remain unusable until the next app restart, which we can live with (for now?).
    private static Lazy<Task<ICacheRepository>> CreateGetCacheRepository(ICacheRepository repository, string valueFormatVersion)
    {
        return new Lazy<Task<ICacheRepository>>(async () =>
        {
            await repository.EnsureValueFormatVersionAsync(valueFormatVersion, CancellationToken.None).ConfigureAwait(false);

            return repository;
        });
    }

    private static string GetShareCacheKey(ShareId shareId)
    {
        return $"share:{shareId}:key";
    }

    private static string GetVolumeOwnerCacheKey(VolumeId volumeId)
    {
        return $"volume:{volumeId}:owner";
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
                var repositoryValueOrNone = await TryReadValueFromRepositoryAsync(key, typeInfo, convertToCacheHitOption, ct).ConfigureAwait(false);

                if (repositoryValueOrNone.TryGetValue(out var repositoryValue))
                {
                    return repositoryValue;
                }

                var value = await factory.Invoke(ct).ConfigureAwait(false);

                await WriteValueToRepositoryAsync(key, value, typeInfo, ct).ConfigureAwait(false);

                return value;
            },
            cancellationToken);
    }

    private ValueTask SetAsync<T>(string key, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        _memoryCache.Set(key, value);

        return WriteValueToRepositoryAsync(key, value, typeInfo, cancellationToken);
    }

    private async ValueTask<Option<T>> TryReadValueFromRepositoryAsync<T>(
        string key,
        JsonTypeInfo<T> typeInfo,
        Func<T?, Option<T>> convertToCacheHitOption,
        CancellationToken cancellationToken)
    {
        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is null)
        {
            return Option<T>.None;
        }

        return await repo.TryGetDeserializedValueAsync(key, typeInfo, convertToCacheHitOption, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteValueToRepositoryAsync<T>(string key, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is null)
        {
            return;
        }

        await repo.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, typeInfo), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteSecretsToRepositoryAsync<TSecrets>(
        string key,
        TSecrets secrets,
        SecretsEntryExporter<TSecrets> export,
        CancellationToken cancellationToken)
    {
        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is null)
        {
            return;
        }

        await repo.SetAsync(key, export.Invoke(secretsExporter, key, secrets), cancellationToken).ConfigureAwait(false);
    }

    // A stored entry that cannot be decrypted means that the key is not the one that wrote it, or that the data was tampered with or moved: the
    // whole second-level cache is discarded, as its entries cannot be trusted. An entry that decrypts but cannot be read is of no use alone: it
    // is removed, so that it is fetched or decrypted again and the entry written again. Memory is left alone, which holds nothing for the
    // entry, or a live entry that something else just put there.
    private async ValueTask<Option<TSecrets>> TryReadSecretsFromRepositoryAsync<TSecrets>(
        string key,
        SecretsEntryImporter<TSecrets> import,
        CancellationToken cancellationToken)
    {
        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is null)
        {
            return Option<TSecrets>.None;
        }

        var bytes = await repo.TryGetAsync(key, cancellationToken).ConfigureAwait(false);

        if (bytes is null)
        {
            return Option<TSecrets>.None;
        }

        var imported = import.Invoke(secretsExporter, key, bytes);

        if (imported.TryGetValueElseError(out var secrets, out var error))
        {
            return Option<TSecrets>.Some(secrets);
        }

        if (error is SecretsImportError.DecryptionFailed)
        {
            await repo.ClearAsync().ConfigureAwait(false);
        }
        else if (error is SecretsImportError.UnreadableContent)
        {
            await repo.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
        }

        return Option<TSecrets>.None;
    }

    private async ValueTask RemoveAsync(string key, CancellationToken cancellationToken)
    {
        _memoryCache.Remove(key);

        var repo = await GetRepositoryAsync().ConfigureAwait(false);

        if (repo is not null)
        {
            await repo.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
        }
    }

    // The version-checked repository, or null if there is none.
    private async ValueTask<ICacheRepository?> GetRepositoryAsync()
    {
        return _getCacheRepository is null ? null : await _getCacheRepository.Value.ConfigureAwait(false);
    }
}
