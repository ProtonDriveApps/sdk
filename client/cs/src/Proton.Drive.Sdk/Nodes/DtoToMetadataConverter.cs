using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Api.Folders;
using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Api.Photos;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Telemetry;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

internal static partial class DtoToMetadataConverter
{
    public static async Task<NodeMetadataConversionResult> ConvertDtoToNodeMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        LinkDetailsDto linkDetailsDto,
        NodeDecryptionSecrets secrets,
        CancellationToken cancellationToken)
    {
        var conversionResult = linkDetailsDto.Link.Type switch
        {
            LinkType.Folder => NodeMetadataConversionResult.FromFolder(
                await ConvertFolderMetadataAsync(
                    client,
                    volumeId,
                    linkDetailsDto,
                    linkDetailsDto.Folder ?? throw new InvalidOperationException("Node is a folder, but folder properties are missing"),
                    secrets,
                    cancellationToken).ConfigureAwait(false)),

            LinkType.File => NodeMetadataConversionResult.FromFile(
                await ConvertFileMetadataAsync(
                    client,
                    volumeId,
                    linkDetailsDto,
                    secrets,
                    cancellationToken).ConfigureAwait(false)),

            LinkType.Album => NodeMetadataConversionResult.FromFolder(
                await ConvertAlbumMetadataAsync(
                    client,
                    volumeId,
                    linkDetailsDto,
                    linkDetailsDto.Album ?? throw new InvalidOperationException("Node is an album, but album properties are missing"),
                    secrets,
                    cancellationToken).ConfigureAwait(false)),

            // FIXME: handle other existing node types, and determine a way for forward compatibility or degraded result in case a new node type is introduced
            var linkType => throw new NotSupportedException($"Link type {linkType} is not supported."),
        };

        if (conversionResult.FailedDecryptionFields.Count > 0)
        {
            TelemetryRecorder.TryRecordDecryptionError(
                client,
                conversionResult.Metadata.Node.Uid,
                linkDetailsDto.Link,
                linkDetailsDto.File?.ActiveRevision ?? linkDetailsDto.Photo?.ActiveRevision,
                conversionResult.FailedDecryptionFields);
        }

        return conversionResult;
    }

    private static async Task<FileMetadataConversionResult> ConvertFileMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        LinkDetailsDto linkDetailsDto,
        NodeDecryptionSecrets secrets,
        CancellationToken cancellationToken)
    {
        var linkDto = linkDetailsDto.Link;
        var fileDto = linkDetailsDto.File ?? linkDetailsDto.Photo;
        var membershipDto = linkDetailsDto.Membership;

        if (fileDto is null)
        {
            // FIXME: handle missing file information with degraded node
            throw new InvalidOperationException("Node is a file, but file properties are missing");
        }

        if (linkDto.State is LinkState.Draft)
        {
            // We don't currently expect draft nodes
            throw new NotSupportedException("Draft nodes are not supported");
        }

        if (fileDto.ActiveRevision is not { } activeRevisionDto)
        {
            // FIXME: handle missing revision information with degraded node
            throw new InvalidOperationException("Node is a non-draft file, but active revision properties are missing");
        }

        var uid = new NodeUid(volumeId, linkDto.Id);
        var parentUid = linkDto.ParentId is not null ? (NodeUid?)new NodeUid(uid.VolumeId, linkDto.ParentId.Value) : null;

        var (role, directRole) = await GetRolesAsync(client, volumeId, membershipDto, cancellationToken).ConfigureAwait(false);

        var verificationKeys = await client.AccountKeyProvider.GetFileVerificationKeysAsync(
            activeRevisionDto.SignatureEmailAddress,
            linkDto.SignatureEmailAddress,
            linkDto.NameSignatureEmailAddress,
            hasMembership: membershipDto is not null,
            membershipDto?.InviterEmailAddress,
            cancellationToken).ConfigureAwait(false);

        var decryptedFile = client.Cryptography.Node.DecryptFile(linkDto, fileDto, activeRevisionDto, secrets, membershipDto, verificationKeys);

        var membership = BuildMembership(role, membershipDto, decryptedFile.Link.InvitationAuthor);

        NodeOperations.ValidateName(DecodeName(decryptedFile.Link.Name), out var nameResult);

        var extendedAttributesResult = ExtendedAttributesReader.Read(decryptedFile.ExtendedAttributes);

        ExtendedAttributes? extendedAttributes = null;
        if (extendedAttributesResult.TryGetValue(out var readExtendedAttributes))
        {
            extendedAttributes = readExtendedAttributes;
        }

        var thumbnails = activeRevisionDto.Thumbnails.Select(dto => new ThumbnailHeader(dto.Id, (ThumbnailType)dto.Type)).ToList().AsReadOnly();
        var additionalMetadata = extendedAttributes?.AdditionalMetadata?.Select(x => new AdditionalMetadataProperty(x.Key, x.Value)).ToList().AsReadOnly();
        var modificationTimeResult = extendedAttributes?.Common?.ModificationTime;

        return BuildFileMetadata(
            linkDetailsDto,
            decryptedFile,
            nameResult,
            uid,
            parentUid,
            linkDto,
            fileDto,
            activeRevisionDto,
            extendedAttributesResult,
            extendedAttributes,
            modificationTimeResult,
            thumbnails,
            additionalMetadata,
            membershipDto,
            directRole,
            membership);
    }

    private static async ValueTask<FolderMetadataConversionResult> ConvertFolderMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        LinkDetailsDto linkDetailsDto,
        FolderDto folderDto,
        NodeDecryptionSecrets secrets,
        CancellationToken cancellationToken)
    {
        var linkDto = linkDetailsDto.Link;
        var membershipDto = linkDetailsDto.Membership;

        var uid = new NodeUid(volumeId, linkDto.Id);
        var parentUid = linkDto.ParentId is not null ? (NodeUid?)new NodeUid(uid.VolumeId, linkDto.ParentId.Value) : null;

        var (role, directRole) = await GetRolesAsync(client, volumeId, membershipDto, cancellationToken).ConfigureAwait(false);

        var verificationKeys = await client.AccountKeyProvider.GetFolderVerificationKeysAsync(
            linkDto.SignatureEmailAddress,
            linkDto.NameSignatureEmailAddress,
            hasMembership: membershipDto is not null,
            membershipDto?.InviterEmailAddress,
            cancellationToken).ConfigureAwait(false);

        var decryptedFolder = client.Cryptography.Node.DecryptFolder(
            linkDto,
            folderDto.HashKey,
            folderDto.ExtendedAttributes,
            secrets,
            membershipDto,
            verificationKeys);

        var membership = BuildMembership(role, membershipDto, decryptedFolder.Link.InvitationAuthor);

        NodeOperations.ValidateName(DecodeName(decryptedFolder.Link.Name), out var nameResult);

        return BuildFolderMetadata(
            decryptedFolder,
            nameResult,
            ExtendedAttributesReader.Read(decryptedFolder.ExtendedAttributes),
            uid,
            parentUid,
            linkDto,
            linkDetailsDto.Sharing,
            membershipDto,
            directRole,
            membership);
    }

    private static Result<string, DecryptionError> DecodeName(Result<ReadOnlyMemory<byte>, DecryptionError> name)
    {
        return name.TryGetValueElseError(out var nameBytes, out var error) ? NodeNameEncoding.GetString(nameBytes) : error;
    }

    private static async ValueTask<FolderMetadataConversionResult> ConvertAlbumMetadataAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        LinkDetailsDto linkDetailsDto,
        AlbumDto albumDto,
        NodeDecryptionSecrets secrets,
        CancellationToken cancellationToken)
    {
        // Albums decrypt like folders; the album metadata (photo count, cover photo, last activity time)
        // comes from the link details and is layered onto an AlbumNode.
        var folderDto = new FolderDto { HashKey = albumDto.HashKey, ExtendedAttributes = albumDto.ExtendedAttributes };

        var folderResult = await ConvertFolderMetadataAsync(client, volumeId, linkDetailsDto, folderDto, secrets, cancellationToken)
            .ConfigureAwait(false);

        var coverPhotoUid = albumDto.CoverLinkId is { } coverLinkId ? new NodeUid(volumeId, coverLinkId) : (NodeUid?)null;

        var albumNode = new AlbumNode(folderResult.Metadata.Node)
        {
            PhotoCount = albumDto.PhotoCount,
            CoverPhotoUid = coverPhotoUid,
            LastActivityTime = albumDto.LastActivityTime,
        };

        return folderResult with { Metadata = folderResult.Metadata with { Node = albumNode } };
    }

    private static FileMetadataConversionResult BuildFileMetadata(
        LinkDetailsDto linkDetailsDto,
        DecryptedFile decryptedFile,
        Result<string, ProtonDriveError> nameResult,
        NodeUid uid,
        NodeUid? parentUid,
        LinkDto linkDto,
        FileDto fileDto,
        ActiveRevisionDto activeRevisionDto,
        Result<ExtendedAttributes?, ProtonDriveError> extendedAttributesResult,
        ExtendedAttributes? extendedAttributes,
        Result<DateTimeOffset, ProtonDriveError>? modificationTimeResult,
        ReadOnlyCollection<ThumbnailHeader> thumbnails,
        ReadOnlyCollection<AdditionalMetadataProperty>? additionalMetadata,
        ShareMembershipSummaryDto? membershipDto,
        MemberRole directRole,
        Membership? membership)
    {
        var (nodeErrors, failedDecryptionFields) = CollectFileDecryptionFailures(
            decryptedFile,
            extendedAttributesResult,
            nameResult,
            modificationTimeResult);

        var activeRevision = new Revision
        {
            Uid = new RevisionUid(uid, activeRevisionDto.Id),
            State = RevisionState.Active,
            CreationTime = activeRevisionDto.CreationTime,
            StorageSize = activeRevisionDto.StorageQuotaConsumption,
            ClaimedSize = extendedAttributes?.Common?.Size,
            ClaimedModificationTime = modificationTimeResult?.GetValueOrDefault(),
            ClaimedDigests = new FileContentDigests
            {
                Sha1 = extendedAttributes?.Common?.Digests?.Sha1,
                Sha1Verified = extendedAttributesResult.IsSuccess && (activeRevisionDto.ChecksumVerified ?? false),
            },
            Thumbnails = thumbnails,
            ClaimedAdditionalMetadata = additionalMetadata,
            ContentAuthor = decryptedFile.ContentAuthor,
        };

        var ownedBy = MapOwnedBy(linkDto.OwnedBy);
        var isShared = linkDetailsDto.Sharing is not null;
        var isSharedByUrl = linkDetailsDto.Sharing?.ShareUrlId is not null;
        var deprecatedShareId = linkDetailsDto.Sharing?.ShareId.ToString();

        var node = linkDetailsDto.Photo is { } photo
            ? new PhotoNode
            {
                Uid = uid,
                ParentUid = parentUid,
                Name = nameResult,
                NameAuthor = decryptedFile.Link.NameAuthor,
                KeyAuthor = decryptedFile.Link.KeyAuthor,
                CreationTime = linkDto.CreationTime,
                TrashTime = linkDto.TrashTime,
                MediaType = fileDto.MediaType,
                ActiveRevision = activeRevision,
                TotalStorageSize = fileDto.TotalSizeOnStorage,
                CaptureTime = photo.CaptureTime,
                AlbumUids = photo.AlbumInclusions.Select(a => new NodeUid(uid.VolumeId, a.Id)).ToList(),
                Tags = photo.Tags,
                RelatedPhotoUids = photo.RelatedPhotosLinkIds.Select(id => new NodeUid(uid.VolumeId, new LinkId(id))).ToList(),
                ContentHash = photo.ContentHash,
                OwnedBy = ownedBy,
                IsShared = isShared,
                IsSharedByUrl = isSharedByUrl,
                DirectRole = directRole,
                Membership = membership,
                DeprecatedShareId = deprecatedShareId,
                Errors = nodeErrors,
            }
            : new FileNode
            {
                Uid = uid,
                ParentUid = parentUid,
                Name = nameResult,
                NameAuthor = decryptedFile.Link.NameAuthor,
                KeyAuthor = decryptedFile.Link.KeyAuthor,
                CreationTime = linkDto.CreationTime,
                TrashTime = linkDto.TrashTime,
                MediaType = fileDto.MediaType,
                ActiveRevision = activeRevision,
                TotalStorageSize = fileDto.TotalSizeOnStorage,
                OwnedBy = ownedBy,
                IsShared = isShared,
                IsSharedByUrl = isSharedByUrl,
                DirectRole = directRole,
                Membership = membership,
                DeprecatedShareId = deprecatedShareId,
                Errors = nodeErrors,
            };

        return new FileMetadataConversionResult(
            new FileMetadata(node, decryptedFile.Secrets, membershipDto?.ShareId, linkDto.NameHashDigest),
            failedDecryptionFields);
    }

    private static (List<ProtonDriveError> NodeErrors, Dictionary<EncryptedField, ProtonDriveError> FailedDecryptionFields) CollectFileDecryptionFailures(
        DecryptedFile decryptedFile,
        Result<ExtendedAttributes?, ProtonDriveError> extendedAttributesResult,
        Result<string, ProtonDriveError> nameResult,
        Result<DateTimeOffset, ProtonDriveError>? modificationTimeResult)
    {
        return CollectDecryptionFailures(
            decryptedFile.Link.KeyDecryptionError,
            decryptedFile.ContentKeyDecryptionError,
            EncryptedField.NodeContentKey,
            extendedAttributesResult,
            nameResult,
            modificationTimeResult);
    }

    private static FolderMetadataConversionResult BuildFolderMetadata(
        DecryptedFolder decryptedFolder,
        Result<string, ProtonDriveError> nameResult,
        Result<ExtendedAttributes?, ProtonDriveError> extendedAttributesResult,
        NodeUid uid,
        NodeUid? parentUid,
        LinkDto linkDto,
        LinkSharingDto? sharing,
        ShareMembershipSummaryDto? membershipDto,
        MemberRole directRole,
        Membership? membership)
    {
        var (nodeErrors, failedDecryptionFields) = CollectFolderDecryptionFailures(decryptedFolder, extendedAttributesResult, nameResult);

        var node = new FolderNode
        {
            Uid = uid,
            ParentUid = parentUid,
            Name = nameResult,
            NameAuthor = decryptedFolder.Link.NameAuthor,
            KeyAuthor = decryptedFolder.Link.KeyAuthor,
            CreationTime = linkDto.CreationTime,
            TrashTime = linkDto.TrashTime,
            OwnedBy = MapOwnedBy(linkDto.OwnedBy),
            IsShared = sharing is not null,
            IsSharedByUrl = sharing?.ShareUrlId is not null,
            DirectRole = directRole,
            Membership = membership,
            DeprecatedShareId = sharing?.ShareId.ToString(),
            Errors = nodeErrors,
        };

        return new FolderMetadataConversionResult(
            new FolderMetadata(node, decryptedFolder.Secrets, membershipDto?.ShareId, linkDto.NameHashDigest),
            failedDecryptionFields);
    }

    private static (List<ProtonDriveError> NodeErrors, Dictionary<EncryptedField, ProtonDriveError> FailedDecryptionFields) CollectFolderDecryptionFailures(
        DecryptedFolder decryptedFolder,
        Result<ExtendedAttributes?, ProtonDriveError> extendedAttributesResult,
        Result<string, ProtonDriveError> nameResult)
    {
        return CollectDecryptionFailures(
            decryptedFolder.Link.KeyDecryptionError,
            decryptedFolder.HashKeyDecryptionError,
            EncryptedField.NodeHashKey,
            extendedAttributesResult,
            nameResult,
            modificationTimeResult: null);
    }

    // The same rule for every kind of node: the decryption error of the key, otherwise the decryption error of each part that depends on the
    // key, then the errors of reading what was decrypted. Only decryption errors are recorded as decryption failures, for the key, the name and
    // the parts that depend on the key; an invalid name and the reading errors are not.
    private static (List<ProtonDriveError> NodeErrors, Dictionary<EncryptedField, ProtonDriveError> FailedDecryptionFields) CollectDecryptionFailures(
        DecryptionError? keyError,
        DecryptionError? keyDependentPartError,
        EncryptedField keyDependentPartField,
        Result<ExtendedAttributes?, ProtonDriveError> extendedAttributesResult,
        Result<string, ProtonDriveError> nameResult,
        Result<DateTimeOffset, ProtonDriveError>? modificationTimeResult)
    {
        Dictionary<EncryptedField, ProtonDriveError> failedDecryptionFields = [];
        List<ProtonDriveError> nodeErrors = [];

        if (nameResult.TryGetError(out var nameError) && nameError is DecryptionError)
        {
            failedDecryptionFields.Add(EncryptedField.NodeName, nameError);
        }

        if (keyError is not null)
        {
            // What depends on the key was not decrypted, and has no error of its own.
            nodeErrors.Add(keyError);
            failedDecryptionFields.Add(EncryptedField.NodeKey, keyError);

            return (nodeErrors, failedDecryptionFields);
        }

        if (keyDependentPartError is not null)
        {
            nodeErrors.Add(keyDependentPartError);
            failedDecryptionFields.Add(keyDependentPartField, keyDependentPartError);
        }

        if (extendedAttributesResult.TryGetError(out var extendedAttributesError))
        {
            nodeErrors.Add(extendedAttributesError);

            if (extendedAttributesError is DecryptionError)
            {
                failedDecryptionFields.Add(EncryptedField.NodeExtendedAttributes, extendedAttributesError);
            }
        }

        if (modificationTimeResult?.TryGetError(out var modificationTimeError) == true)
        {
            nodeErrors.Add(new ExtendedAttributesDeserializationError("Could not read item's modification time", modificationTimeError));
        }

        return (nodeErrors, failedDecryptionFields);
    }

    private static async Task<(MemberRole Role, MemberRole DirectRole)> GetRolesAsync(
        ProtonDriveClient client,
        VolumeId volumeId,
        ShareMembershipSummaryDto? membershipDto,
        CancellationToken cancellationToken)
    {
        var logger = client.Telemetry.GetLogger("Node metadata");
        var role = MapMemberRole(logger, membershipDto?.Permissions);

        var isOnOwnVolume = await VolumeOperations.IsOwnVolumeAsync(client, volumeId, cancellationToken).ConfigureAwait(false);

        return (role, isOnOwnVolume ? MemberRole.Admin : role);
    }

    private static Membership? BuildMembership(
        MemberRole role,
        ShareMembershipSummaryDto? membershipDto,
        Result<Author, SignatureVerificationError>? invitationAuthor)
    {
        if (membershipDto is null)
        {
            return null;
        }

        // The decryption verifies the inviter of every membership that it is given.
        if (invitationAuthor is not { } sharedBy)
        {
            throw new InvalidOperationException("The decryption did not verify the inviter of the membership");
        }

        return new Membership
        {
            Role = role,
            InviteTime = membershipDto.InviteTime,
            SharedBy = sharedBy,
        };
    }

    private static MemberRole MapMemberRole(ILogger logger, ShareMemberPermissions? permissions)
    {
        if (permissions is null)
        {
            return MemberRole.Inherited;
        }

        switch (permissions.Value)
        {
            case ShareMemberPermissions.Read:
                return MemberRole.Viewer;
            case ShareMemberPermissions.Read | ShareMemberPermissions.Write:
                return MemberRole.Editor;
            case ShareMemberPermissions.Read | ShareMemberPermissions.Write | ShareMemberPermissions.Admin:
                return MemberRole.Admin;
            default:
                // The user has access to the data, thus at minimum it can view.
                LogUnknownSharingPermissions(logger, permissions.Value);
                return MemberRole.Viewer;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unknown sharing permissions: {Permissions}")]
    private static partial void LogUnknownSharingPermissions(ILogger logger, ShareMemberPermissions permissions);

    private static OwnedBy MapOwnedBy(OwnedByDto? dto) => new(dto?.Email, dto?.Organization);
}
