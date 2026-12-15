namespace Proton.Drive.Sdk.Nodes.Download;

internal static class BlockTransferTargets
{
    // Returns null when the block is gone; download URLs are short-lived, so a fresh one is asked for each time.
    public static async ValueTask<(string BareUrl, string Token)?> GetAsync(
        ProtonDriveClient client,
        RevisionUid revisionUid,
        int index,
        CancellationToken cancellationToken)
    {
        var revisionResponse = await client.Api.Files.GetRevisionAsync(
            revisionUid.NodeUid.VolumeId,
            revisionUid.NodeUid.LinkId,
            revisionUid.RevisionId,
            fromBlockIndex: index,
            pageSize: 1,
            withoutBlockUrls: false,
            cancellationToken).ConfigureAwait(false);

        var block = revisionResponse.Revision.Blocks.FirstOrDefault(b => b.Index == index);

        return block is null ? null : (block.BareUrl, block.Token);
    }
}
