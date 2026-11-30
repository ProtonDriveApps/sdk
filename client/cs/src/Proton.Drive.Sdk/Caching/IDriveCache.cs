using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes;
using Proton.Drive.Sdk.Volumes;

namespace Proton.Drive.Sdk.Caching;

internal interface IDriveCache
{
    ValueTask<VolumeId?> GetOrCreateMainVolumeIdAsync(Func<CancellationToken, ValueTask<VolumeId?>> factory, CancellationToken cancellationToken);

    ValueTask SetMainVolumeIdAsync(VolumeId? volumeId, CancellationToken cancellationToken);

    ValueTask<VolumeId?> GetOrCreatePhotosVolumeIdAsync(Func<CancellationToken, ValueTask<VolumeId?>> factory, CancellationToken cancellationToken);

    ValueTask SetPhotosVolumeIdAsync(VolumeId? volumeId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the share secrets from memory, else from what the repository stores, else from <paramref name="factory"/>, whose result is
    /// stored. A stored entry that cannot be read is removed. Concurrent callers for the same share share a single execution.
    /// </summary>
    ValueTask<ShareSecrets> GetOrCreateShareAsync(
        ShareId shareId,
        Func<CancellationToken, ValueTask<ShareSecrets>> factory,
        CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the share secrets in memory and stores them in the repository.
    /// </summary>
    ValueTask SetShareAsync(ShareId shareId, ShareSecrets secrets, CancellationToken cancellationToken);

    ValueTask RemoveShareAsync(ShareId shareId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the entry of a node from memory, else from what the repository stores, which is then kept in memory. A stored entry that cannot
    /// be read is removed, as if there were none.
    /// </summary>
    /// <returns>The entry, or null if the cache has none for the node.</returns>
    ValueTask<FileOrFolderSecrets?> TryGetNodeAsync(NodeUid nodeId, CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the entry of a node in memory and stores it in the repository.
    /// </summary>
    ValueTask SetNodeAsync(NodeUid nodeId, FileOrFolderSecrets secrets, CancellationToken cancellationToken);

    ValueTask RemoveNodeAsync(NodeUid nodeId, CancellationToken cancellationToken);

    ValueTask ClearAsync();
}
