using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Nodes.Upload;
using Proton.Sdk;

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

        var extendedAttributes = await ReadExtendedAttributesAsync(
            client, revisionResponse.Revision, contentReadingSecrets, cancellationToken).ConfigureAwait(false);

        var commonAttributes = extendedAttributes.TryGetValueElseError(out var attributes, out var attributesException) ? attributes?.Common : null;

        return new DownloadState(
            revisionUid,
            contentReadingSecrets,
            revisionResponse.Revision,
            commonAttributes?.Size,
            queueToken,
            client.Telemetry.GetLogger("Download state"))
        {
            ClaimedBlockSizes = commonAttributes?.BlockSizes,
            ExtendedAttributesException = attributesException,
        };
    }

    public static RevisionReader OpenForReading(ProtonDriveClient client, DownloadState downloadState)
    {
        return new RevisionReader(client, downloadState);
    }

    public static async ValueTask<Result<ExtendedAttributes?, Exception>> ReadExtendedAttributesAsync(
        ProtonDriveClient client,
        RevisionDto revision,
        ContentReadingSecrets secrets,
        CancellationToken cancellationToken)
    {
        var contentAuthorKeys = await client.AccountKeyProvider.GetAuthorKeysAsync(revision.SignatureEmailAddress, cancellationToken).ConfigureAwait(false);

        var decryptedExtendedAttributes = client.Cryptography.Revision.DecryptExtendedAttributes(secrets, revision.ExtendedAttributes, contentAuthorKeys);

        return ExtendedAttributesReader.Read(decryptedExtendedAttributes);
    }
}
