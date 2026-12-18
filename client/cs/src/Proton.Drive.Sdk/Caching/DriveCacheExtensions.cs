using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Caching;

internal static class DriveCacheExtensions
{
    /// <summary>
    /// Keeps what a node conversion produced: the secrets of the node, and the owner of its volume, which is the same for every node of the volume.
    /// </summary>
    public static async ValueTask SetNodeMetadataAsync(this IDriveCache cache, NodeMetadata metadata, CancellationToken cancellationToken)
    {
        var uid = metadata.Node.Uid;

        await cache.SetNodeAsync(uid, metadata.Secrets, cancellationToken).ConfigureAwait(false);
        await cache.SetVolumeOwnerAsync(uid.VolumeId, metadata.Node.OwnedBy, cancellationToken).ConfigureAwait(false);
    }
}
