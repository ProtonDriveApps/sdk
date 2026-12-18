using System.Runtime.CompilerServices;
using System.Text.Json;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Folders;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Serialization;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes;

internal static class FolderOperations
{
    public static async ValueTask<FolderSecrets> GetSecretsAsync(ProtonDriveClient client, NodeUid uid, CancellationToken cancellationToken)
    {
        var secrets = await NodeOperations.GetSecretsAsync(client, uid, cancellationToken).ConfigureAwait(false);

        if (!secrets.FileOrFolder.TryGetSecond(out var folderSecrets))
        {
            throw new InvalidOperationException($"Node {uid} is not a folder.");
        }

        return folderSecrets;
    }

    public static async IAsyncEnumerable<NodeUid> EnumerateChildrenAsync(
        ProtonDriveClient client,
        NodeUid folderUid,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var anchorLinkId = default(LinkId?);
        var mustTryMoreResults = true;

        while (mustTryMoreResults)
        {
            var response = await client.Api.Folders.GetChildrenAsync(folderUid.VolumeId, folderUid.LinkId, anchorLinkId, cancellationToken)
                .ConfigureAwait(false);

            mustTryMoreResults = response.MoreResultsExist;
            anchorLinkId = response.AnchorId;

            foreach (var childLinkId in response.LinkIds)
            {
                yield return new NodeUid(folderUid.VolumeId, childLinkId);
            }
        }
    }

    public static async ValueTask<FolderNode> CreateAsync(
        ProtonDriveClient client,
        NodeUid parentUid,
        string name,
        DateTimeOffset? lastModificationTime,
        CancellationToken cancellationToken)
    {
        if (NodeOperations.ValidateName(name) is { } validationException)
        {
            throw validationException;
        }

        var volumeOwnerOrNull = await client.Cache.TryGetVolumeOwnerAsync(parentUid.VolumeId, cancellationToken).ConfigureAwait(false);
        if (volumeOwnerOrNull is not { } volumeOwner)
        {
            // Fetching the parent fills the cache with the owner of the volume.
            var parentResult = await client.GetNodeAsync(parentUid, cancellationToken).ConfigureAwait(false);
            if (parentResult is null)
            {
                throw new ParentFolderNotFoundException(parentUid);
            }

            volumeOwner = parentResult.OwnedBy;
        }

        NodeCreationSecrets parentSecrets;
        Address membershipAddress;
        try
        {
            parentSecrets = await GetSecretsToCreateChildAsync(client, parentUid, cancellationToken).ConfigureAwait(false);

            membershipAddress = await NodeOperations.GetMembershipAddressAsync(client, parentUid, cancellationToken).ConfigureAwait(false);
        }
        catch (NodeNotFoundException e) when (e.NodeUid == parentUid)
        {
            throw new ParentFolderNotFoundException(parentUid, e);
        }
        catch (ProtonApiException<DetailedApiResponse> e) when (e.Code is DriveApiResponseCodes.DoesNotExist)
        {
            throw new ParentFolderNotFoundException(parentUid, e);
        }

        var extendedAttributes = new ExtendedAttributes
        {
            Common = new CommonExtendedAttributes
            {
                ModificationTime = lastModificationTime,
            },
        };

        var extendedAttributesUtf8Bytes = JsonSerializer.SerializeToUtf8Bytes(extendedAttributes, DriveApiSerializerContext.Default.ExtendedAttributes);

        var signingKey = await client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);

        var creationPayload = client.Cryptography.Node.PrepareFolderCreation(
            parentSecrets,
            NodeNameEncoding.GetBytes(name),
            signingKey,
            extendedAttributesUtf8Bytes);

        var request = new FolderCreationRequest
        {
            Name = creationPayload.Node.Name,
            NameHashDigest = creationPayload.Node.NameHashDigest,
            ParentLinkId = parentUid.LinkId,
            Passphrase = creationPayload.Node.Passphrase,
            PassphraseSignature = creationPayload.Node.PassphraseSignature,
            SignatureEmailAddress = membershipAddress.EmailAddress,
            Key = creationPayload.Node.Key,
            HashKey = creationPayload.HashKey,
            ExtendedAttributes = creationPayload.ExtendedAttributes,
        };

        FolderCreationResponse response;
        try
        {
            response = await client.Api.Folders.CreateFolderAsync(parentUid.VolumeId, request, cancellationToken).ConfigureAwait(false);
        }
        catch (ProtonApiException<DetailedApiResponse> e) when (e.Code is DriveApiResponseCodes.AlreadyExists)
        {
            throw new NodeWithSameNameExistsException(parentUid.VolumeId, e);
        }
        catch (ProtonApiException<DetailedApiResponse> e) when (e.Code is DriveApiResponseCodes.DoesNotExist)
        {
            throw new ParentFolderNotFoundException(parentUid, e);
        }

        var folderUid = new NodeUid(parentUid.VolumeId, response.FolderId.Value);

        var secrets = new FileOrFolderSecrets(parentUid, creationPayload.Secrets);

        await client.Cache.SetNodeAsync(folderUid, secrets, cancellationToken).ConfigureAwait(false);

        var author = new Author { EmailAddress = membershipAddress.EmailAddress };

        var isOnOwnVolume = await VolumeOperations.IsOwnVolumeAsync(client, folderUid.VolumeId, cancellationToken).ConfigureAwait(false);

        return new FolderNode
        {
            Uid = folderUid,
            ParentUid = parentUid,
            Name = name,
            NameAuthor = author,
            KeyAuthor = author,
            CreationTime = DateTime.UtcNow,
            OwnedBy = volumeOwner,
            IsShared = false,
            IsSharedByUrl = false,
            DirectRole = isOnOwnVolume ? MemberRole.Admin : MemberRole.Inherited,
            Errors = [],
        };
    }

    /// <summary>
    /// Gets the secrets of a folder that a child is created in, or whose child is renamed, which has to hold the key and the hash key
    /// of the folder.
    /// </summary>
    public static async ValueTask<NodeCreationSecrets> GetSecretsToCreateChildAsync(
        ProtonDriveClient client,
        NodeUid folderUid,
        CancellationToken cancellationToken)
    {
        var folderSecrets = await GetSecretsAsync(client, folderUid, cancellationToken).ConfigureAwait(false);

        return client.Cryptography.Node.GetNodeCreationSecretsOrThrow(folderSecrets, folderUid);
    }
}
