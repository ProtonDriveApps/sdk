namespace Proton.Drive.Sdk.Nodes.Download;

/// <summary>Opens a seekable stream of a revision's content, apart from the whole-file download, which it leaves unchanged.</summary>
internal static class SeekableDownload
{
    public static async ValueTask<Stream> OpenAsync(
        ProtonDriveClient client,
        RevisionUid revisionUid,
        long queueToken,
        int cachedBlockCount,
        CancellationToken cancellationToken)
    {
        SeekableRevisionStream.CheckCachedBlockCount(cachedBlockCount);

        var downloadState = await RevisionOperations.CreateDownloadStateAsync(client, revisionUid, queueToken, cancellationToken).ConfigureAwait(false);

        var blockSizes = GetBlockSizes(downloadState);

        return Open(client, downloadState, blockSizes, cachedBlockCount);
    }

    public static SeekableRevisionStream Open(
        ProtonDriveClient client,
        DownloadState downloadState,
        IReadOnlyList<int> blockSizes,
        int cachedBlockCount = SeekableRevisionStream.DefaultCachedBlockCount)
    {
        var layout = new BlockLayout(blockSizes);
        var reader = new BlockContentReader(client, downloadState);

        return new SeekableRevisionStream(
            layout,
            (index, cancellationToken) => reader.ReadBlockAsync(index, layout.GetBlockSize(index), cancellationToken),
            cachedBlockCount);
    }

    public static IReadOnlyList<int> GetBlockSizes(DownloadState downloadState)
    {
        if (downloadState.ExtendedAttributesException is { } exception)
        {
            throw new SeekingNotSupportedException("This file cannot be read in parts. Download the whole file instead.", exception);
        }

        var blockSizes = downloadState.ClaimedBlockSizes;
        var claimedSize = downloadState.ClaimedSize;

        if (blockSizes is null || (blockSizes.Count == 0 && claimedSize is not 0) || (claimedSize is { } size && blockSizes.Sum(x => (long)x) != size))
        {
            throw new SeekingNotSupportedException();
        }

        return blockSizes;
    }
}
