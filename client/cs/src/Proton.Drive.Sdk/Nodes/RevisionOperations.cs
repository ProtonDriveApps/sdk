using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;

namespace Proton.Drive.Sdk.Nodes;

internal static class RevisionOperations
{
    public static RevisionWriter OpenForWriting(
        ProtonDriveClient client,
        RevisionDraft draft,
        long queueToken)
    {
        return new RevisionWriter(client, draft, queueToken, client.TargetBlockSize);
    }

    public static async ValueTask<DownloadState> CreateDownloadStateAsync(
        ProtonDriveClient client,
        RevisionUid revisionUid,
        long queueToken,
        CancellationToken cancellationToken)
    {
        var (fileUid, revisionId) = revisionUid;

        var fileSecretsTask = FileOperations.GetSecretsAsync(client, revisionUid.NodeUid, cancellationToken).AsTask();

        var revisionTask = client.Api.Files.GetRevisionAsync(
            fileUid.VolumeId,
            fileUid.LinkId,
            revisionId,
            RevisionReader.MinBlockIndex,
            RevisionReader.DefaultBlockPageSize,
            withoutBlockUrls: false,
            cancellationToken).AsTask();

        await Task.WhenAll(fileSecretsTask, revisionTask).ConfigureAwait(false);

        var fileSecrets = await fileSecretsTask.ConfigureAwait(false);
        var revisionResponse = await revisionTask.ConfigureAwait(false);

        var contentReadingSecrets = client.Cryptography.Revision.GetContentReadingSecretsOrThrow(fileSecrets, revisionUid.NodeUid);

        var claimedSize = await GetClaimedSizeAsync(client, revisionResponse.Revision, contentReadingSecrets, cancellationToken).ConfigureAwait(false);

        return new DownloadState(
            revisionUid,
            contentReadingSecrets,
            revisionResponse.Revision,
            claimedSize,
            queueToken,
            client.Telemetry.GetLogger("Download state"));
    }

    public static RevisionReader OpenForReading(ProtonDriveClient client, DownloadState downloadState)
    {
        return new RevisionReader(client, downloadState);
    }

    public static async ValueTask<long?> GetClaimedSizeAsync(
        ProtonDriveClient client,
        RevisionDto revision,
        ContentReadingSecrets secrets,
        CancellationToken cancellationToken)
    {
        var contentAuthorKeys = await client.AccountKeyProvider.GetAuthorKeysAsync(revision.SignatureEmailAddress, cancellationToken).ConfigureAwait(false);

        var decryptedExtendedAttributes = client.Cryptography.Revision.DecryptExtendedAttributes(secrets, revision.ExtendedAttributes, contentAuthorKeys);

        var extendedAttributes = ExtendedAttributesReader.Read(decryptedExtendedAttributes);

        // Whatever cannot be decrypted or read gives no claimed size. The signature is not checked here.
        return extendedAttributes.TryGetValueElseError(out var attributes, out _) ? attributes?.Common?.Size : null;
    }
}
