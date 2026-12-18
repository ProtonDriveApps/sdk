using System.Globalization;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;
using ProtoFailureReason = Proton.Drive.Sdk.CExports.SignatureVerificationFailureReason;
using SdkFailureReason = Proton.Drive.Sdk.Nodes.SignatureVerificationFailureReason;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropConversionExtensions
{
    extension(Nodes.Node node)
    {
        public Node ToInterop()
        {
            var result = new Node();

            switch (node)
            {
                case Nodes.AlbumNode albumNode:
                    result.Album = Nodes.Node.ToInterop(albumNode);
                    break;
                case Nodes.PhotoNode photoNode:
                    result.Photo = Nodes.Node.ToInterop(photoNode);
                    break;
                case Nodes.FolderNode folderNode:
                    result.Folder = Nodes.Node.ToInterop(folderNode);
                    break;

                case Nodes.FileNode fileNode:
                    result.File = Nodes.Node.ToInterop(fileNode);
                    break;
            }

            return result;
        }

        private static AlbumNode ToInterop(Nodes.AlbumNode albumNode)
        {
            var albumNodeProto = new AlbumNode
            {
                Uid = albumNode.Uid.ToString(),
                TreeEventScopeId = albumNode.TreeEventScopeId.ToString(),
                Name = albumNode.Name.ToInterop(),
                CreationTime = albumNode.CreationTime.ToUniversalTime().ToTimestamp(),
                TrashTime = albumNode.TrashTime?.ToUniversalTime().ToTimestamp(),
                NameAuthor = albumNode.NameAuthor.ToInterop(),
                KeyAuthor = albumNode.KeyAuthor.ToInterop(),
                OwnedBy = albumNode.OwnedBy.ToInterop(),
                IsShared = albumNode.IsShared,
                IsSharedByUrl = albumNode.IsSharedByUrl,
                DirectRole = (MemberRole)(int)albumNode.DirectRole,
                PhotoCount = albumNode.PhotoCount,
            };

            if (albumNode.ParentUid != null)
            {
                albumNodeProto.ParentUid = albumNode.ParentUid.ToString();
            }

            if (albumNode.Membership is { } membership)
            {
                albumNodeProto.Membership = membership.ToInterop();
            }

            if (albumNode.CoverPhotoUid is { } coverPhotoUid)
            {
                albumNodeProto.CoverPhotoNodeUid = coverPhotoUid.ToString();
            }

            if (albumNode.LastActivityTime is { } lastActivityTime)
            {
                albumNodeProto.LastActivityTime = lastActivityTime.ToUniversalTime().ToTimestamp();
            }

            if (albumNode.DeprecatedShareId is { Length: > 0 } deprecatedShareId)
            {
                albumNodeProto.DeprecatedShareId = deprecatedShareId;
            }

            albumNodeProto.Errors.AddRange(albumNode.Errors.Select(ToInterop));

            return albumNodeProto;
        }

        private static PhotoNode ToInterop(Nodes.PhotoNode photoNode)
        {
            var photoNodeProto = new PhotoNode
            {
                Uid = photoNode.Uid.ToString(),
                TreeEventScopeId = photoNode.TreeEventScopeId.ToString(),
                Name = photoNode.Name.ToInterop(),
                MediaType = photoNode.MediaType,
                CreationTime = photoNode.CreationTime.ToUniversalTime().ToTimestamp(),
                TrashTime = photoNode.TrashTime?.ToUniversalTime().ToTimestamp(),
                NameAuthor = photoNode.NameAuthor.ToInterop(),
                KeyAuthor = photoNode.KeyAuthor.ToInterop(),
                TotalStorageSize = photoNode.TotalStorageSize,
                OwnedBy = photoNode.OwnedBy.ToInterop(),
                IsShared = photoNode.IsShared,
                IsSharedByUrl = photoNode.IsSharedByUrl,
                DirectRole = (MemberRole)(int)photoNode.DirectRole,
                CaptureTime = photoNode.CaptureTime.ToUniversalTime().ToTimestamp(),
            };

            if (photoNode.ParentUid != null)
            {
                photoNodeProto.ParentUid = photoNode.ParentUid.ToString();
            }

            if (photoNode.Membership is { } membership)
            {
                photoNodeProto.Membership = membership.ToInterop();
            }

            if (photoNode.DeprecatedShareId is { Length: > 0 } deprecatedShareId)
            {
                photoNodeProto.DeprecatedShareId = deprecatedShareId;
            }

            photoNodeProto.ActiveRevision = photoNode.ActiveRevision.ToInterop();
            photoNodeProto.AlbumUids.AddRange(photoNode.AlbumUids.Select(albumUid => albumUid.ToString()));
            photoNodeProto.Tags.AddRange(photoNode.Tags.Where(tag => System.Enum.IsDefined(tag)).Select(tag => (PhotoTag)(int)tag));
            photoNodeProto.RelatedPhotoUids.AddRange(photoNode.RelatedPhotoUids.Select(relatedPhotoUid => relatedPhotoUid.ToString()));
            photoNodeProto.Errors.AddRange(photoNode.Errors.Select(ToInterop));

            if (photoNode.ContentHash is { } contentHash)
            {
                photoNodeProto.ContentHash = ByteString.CopyFrom(contentHash.Span);
            }

            return photoNodeProto;
        }

        private static FolderNode ToInterop(Nodes.FolderNode folderNode)
        {
            var folderNodeProto = new FolderNode
            {
                Uid = folderNode.Uid.ToString(),
                TreeEventScopeId = folderNode.TreeEventScopeId.ToString(),
                Name = folderNode.Name.ToInterop(),
                CreationTime = folderNode.CreationTime.ToUniversalTime().ToTimestamp(),
                TrashTime = folderNode.TrashTime?.ToUniversalTime().ToTimestamp(),
                NameAuthor = folderNode.NameAuthor.ToInterop(),
                KeyAuthor = folderNode.KeyAuthor.ToInterop(),
                OwnedBy = folderNode.OwnedBy.ToInterop(),
                IsShared = folderNode.IsShared,
                IsSharedByUrl = folderNode.IsSharedByUrl,
                DirectRole = (MemberRole)(int)folderNode.DirectRole,
            };

            if (folderNode.ParentUid != null)
            {
                folderNodeProto.ParentUid = folderNode.ParentUid.ToString();
            }

            if (folderNode.Membership is { } membership)
            {
                folderNodeProto.Membership = membership.ToInterop();
            }

            if (folderNode.DeprecatedShareId is { Length: > 0 } deprecatedShareId)
            {
                folderNodeProto.DeprecatedShareId = deprecatedShareId;
            }

            folderNodeProto.Errors.AddRange(folderNode.Errors.Select(ToInterop));

            return folderNodeProto;
        }

        private static FileNode ToInterop(Nodes.FileNode fileNode)
        {
            var fileNodeProto = new FileNode
            {
                Uid = fileNode.Uid.ToString(),
                TreeEventScopeId = fileNode.TreeEventScopeId.ToString(),
                Name = fileNode.Name.ToInterop(),
                MediaType = fileNode.MediaType,
                CreationTime = fileNode.CreationTime.ToUniversalTime().ToTimestamp(),
                TrashTime = fileNode.TrashTime?.ToUniversalTime().ToTimestamp(),
                NameAuthor = fileNode.NameAuthor.ToInterop(),
                KeyAuthor = fileNode.KeyAuthor.ToInterop(),
                TotalStorageSize = fileNode.TotalStorageSize,
                OwnedBy = fileNode.OwnedBy.ToInterop(),
                IsShared = fileNode.IsShared,
                IsSharedByUrl = fileNode.IsSharedByUrl,
                DirectRole = (MemberRole)(int)fileNode.DirectRole,
            };

            if (fileNode.ParentUid != null)
            {
                fileNodeProto.ParentUid = fileNode.ParentUid.ToString();
            }

            if (fileNode.Membership is { } membership)
            {
                fileNodeProto.Membership = membership.ToInterop();
            }

            if (fileNode.DeprecatedShareId is { Length: > 0 } deprecatedShareId)
            {
                fileNodeProto.DeprecatedShareId = deprecatedShareId;
            }

            fileNodeProto.ActiveRevision = fileNode.ActiveRevision.ToInterop();

            fileNodeProto.Errors.AddRange(fileNode.Errors.Select(ToInterop));

            return fileNodeProto;
        }
    }

    extension(Nodes.PhotosTimelineItem item)
    {
        public PhotosTimelineItem ToInterop()
        {
            var itemProto = new PhotosTimelineItem
            {
                NodeUid = item.Uid.ToString(),
                CaptureTime = item.CaptureTime.ToUniversalTime().ToTimestamp(),
                ActiveRevisionUid = item.ActiveRevisionUid.ToString(),
            };

            if (item.Tags is { } tags)
            {
                itemProto.Tags = new PhotoTagList();
                itemProto.Tags.Tags.AddRange(tags.Where(tag => System.Enum.IsDefined(tag)).Select(tag => (PhotoTag)(int)tag));
            }

            return itemProto;
        }
    }

    extension(Nodes.AlbumItem item)
    {
        public AlbumItem ToInterop()
        {
            return new AlbumItem
            {
                NodeUid = item.Uid.ToString(),
                CaptureTime = item.CaptureTime.ToUniversalTime().ToTimestamp(),
                ActiveRevisionUid = item.ActiveRevisionUid.ToString(),
            };
        }
    }

    extension(Devices.Device device)
    {
        public Device ToInterop()
        {
#pragma warning disable CS0612, CS0618 // Device.ShareId is deprecated but must still be propagated
            var result = new Device
            {
                Uid = device.Uid.ToString(),
                Type = (DeviceType)(int)device.Type,
                Name = device.Name.ToInterop(),
                RootFolderUid = device.RootFolderUid.ToString(),
                CreationTime = device.CreationTime.ToUniversalTime().ToTimestamp(),
                ShareId = device.ShareId,
            };
#pragma warning restore CS0612, CS0618

            if (device.LastSyncTime is { } lastSyncTime)
            {
                result.LastSyncTime = lastSyncTime.ToUniversalTime().ToTimestamp();
            }

            return result;
        }
    }

    extension(Events.DriveEvent driveEvent)
    {
        public DriveEvent ToInterop()
        {
            var result = new DriveEvent { Id = driveEvent.Id.ToString() };

            switch (driveEvent)
            {
                case Events.NodeUpdatedEvent nodeUpdated:
                    result.NodeUpdated = new NodeUpdatedEvent
                    {
                        NodeUid = nodeUpdated.NodeUid.ToString(),
                        IsTrashed = nodeUpdated.IsTrashed,
                        IsShared = nodeUpdated.IsShared,
                    };

                    if (nodeUpdated.ParentNodeUid is { } updatedParentNodeUid)
                    {
                        result.NodeUpdated.ParentNodeUid = updatedParentNodeUid.ToString();
                    }

                    break;

                case Events.NodeDeletedEvent nodeDeleted:
                    result.NodeDeleted = new NodeDeletedEvent
                    {
                        NodeUid = nodeDeleted.NodeUid.ToString(),
                    };

                    if (nodeDeleted.ParentNodeUid is { } deletedParentNodeUid)
                    {
                        result.NodeDeleted.ParentNodeUid = deletedParentNodeUid.ToString();
                    }

                    break;

                case Events.SharedWithMeUpdatedEvent:
                    result.SharedWithMeUpdated = new SharedWithMeUpdatedEvent();
                    break;

                case Events.EventsCursorAdvancedEvent:
                    result.CursorAdvanced = new EventsCursorAdvancedEvent();
                    break;

                case Events.EventsContinuityLostEvent:
                    result.ContinuityLost = new EventsContinuityLostEvent();
                    break;

                case Events.EventsScopeAccessLostEvent:
                    result.ScopeAccessLost = new EventsScopeAccessLostEvent();
                    break;

                default:
                    throw new ArgumentException($"Unknown drive event type: {driveEvent.GetType().Name}", nameof(driveEvent));
            }

            return result;
        }
    }

    extension(Exception exception)
    {
        /// <summary>
        /// Converts an exception chain to a drive error: the message of each exception, then its inner exception.
        /// </summary>
        public DriveError ToInterop()
        {
            return new DriveError
            {
                Message = exception.Message,
                InnerError = exception.InnerException?.ToInterop(),
            };
        }
    }

    extension(IReadOnlyDictionary<NodeUid, Result<Exception>> results)
    {
        public NodeResultListResponse ToInterop()
        {
            return new NodeResultListResponse
            {
                Results = { results.Select(pair => ToNodeResultPair(pair.Key, pair.Value)) },
            };
        }
    }

    extension(Nodes.PhotoDuplicateResult result)
    {
        public PhotoDuplicateResult ToInterop()
        {
            var interopResult = new PhotoDuplicateResult
            {
                QueryId = result.QueryId,
                Status = (PhotoDuplicateStatus)(int)result.Status,
            };

            interopResult.Matches.AddRange(result.Matches.Select(match => match.ToInterop()));

            if (result.Error is { } exception)
            {
                interopResult.Error = exception.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);
            }

            return interopResult;
        }
    }

    extension(Nodes.PhotoDuplicateMatch match)
    {
        public PhotoDuplicateMatch ToInterop()
        {
            switch (match)
            {
                case Nodes.PhotoDuplicateMatch.Timeline timeline:
                    var timelineMatch = new PhotoDuplicateTimelineMatch
                    {
                        NodeUid = timeline.NodeUid.ToString(),
                        IsUnfinishedUpload = timeline.IsUnfinishedUpload,
                    };

                    if (timeline.ClientUid is { } clientUid)
                    {
                        timelineMatch.ClientUid = clientUid;
                    }

                    return new PhotoDuplicateMatch { Timeline = timelineMatch };

                case Nodes.PhotoDuplicateMatch.Removed removed:
                    var removedMatch = new PhotoDuplicateRemovedMatch();

                    if (removed.NodeUid is { } removedNodeUid)
                    {
                        removedMatch.NodeUid = removedNodeUid.ToString();
                    }

                    return new PhotoDuplicateMatch { Removed = removedMatch };

                default:
                    throw new ArgumentOutOfRangeException(nameof(match), match, "Unknown photo duplicate match");
            }
        }
    }

    extension(IdentifiedResult<Nodes.NodeUid, Nodes.Node, Exception> result)
    {
        public IdentifiedNodeResult ToInterop()
        {
            var nodeResult = new IdentifiedNodeResult { NodeUid = result.Uid.ToString() };

            if (result.TryGetValueElseError(out var node, out var error))
            {
                nodeResult.Node = node.ToInterop();
            }
            else
            {
                nodeResult.Error = error.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);
            }

            return nodeResult;
        }
    }

    extension(IdentifiedResult<NodeUid, Exception> result)
    {
        public NodeResultPair ToInterop()
        {
            return ToNodeResultPair(result.Uid, result);
        }
    }

    extension(IdentifiedResult<RevisionUid, ReadOnlyMemory<byte>, Exception> result)
    {
        public RevisionThumbnail ToInterop()
        {
            var thumbnail = new RevisionThumbnail { RevisionUid = result.Uid.ToString() };

            if (result.TryGetValueElseError(out var data, out var error))
            {
                thumbnail.Data = ByteString.CopyFrom(data.Span);
            }
            else
            {
                thumbnail.Error = error.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);
            }

            return thumbnail;
        }
    }

    extension(Revision revision)
    {
        public FileRevision ToInterop()
        {
            var protoRevision = new FileRevision
            {
                Uid = revision.Uid.ToString(),
                State = (RevisionState)(int)revision.State,
                CreationTime = revision.CreationTime.ToUniversalTime().ToTimestamp(),
                StorageSize = revision.StorageSize,
                ClaimedSize = revision.ClaimedSize ?? 0,
            };

            if (revision.ClaimedModificationTime is { } claimedModificationTime)
            {
                protoRevision.ClaimedModificationTime = claimedModificationTime.ToString("O", CultureInfo.InvariantCulture);
            }

            if (revision.ClaimedDigests is { } claimedDigests)
            {
                protoRevision.ClaimedDigests = new FileContentDigests
                {
                    Sha1Verified = claimedDigests.Sha1Verified,
                };

                if (claimedDigests.Sha1 is { } sha1)
                {
                    protoRevision.ClaimedDigests.Sha1 = ByteString.CopyFrom(sha1.Span);
                }
            }

            protoRevision.Thumbnails.AddRange(
                revision.Thumbnails.Select(t => new ThumbnailHeader
                {
                    Id = t.Id,
                    Type = (ThumbnailType)(int)t.Type,
                }));

            if (revision.ClaimedAdditionalMetadata is not null)
            {
                protoRevision.ClaimedAdditionalMetadata.AddRange(
                    revision.ClaimedAdditionalMetadata.Select(m => new AdditionalMetadataProperty
                    {
                        Name = m.Name,
                        Utf8JsonValue = ByteString.CopyFromUtf8(m.Value.ToString()),
                    }));
            }

            if (revision.ContentAuthor.HasValue)
            {
                protoRevision.ContentAuthor = revision.ContentAuthor.Value.ToInterop();
            }

            return protoRevision;
        }
    }

    extension(Result<Sdk.Author, Sdk.UnverifiedAuthor> result)
    {
        public AuthorResult ToInterop()
        {
            var authorResult = new AuthorResult();

            if (result.TryGetValueElseError(out var author, out var unverifiedAuthor))
            {
                var authorResultValue = new Author();
                if (author.EmailAddress != null)
                {
                    authorResultValue.EmailAddress = author.EmailAddress;
                }

                authorResult.Value = authorResultValue;
            }
            else
            {
                var claimedAuthor = new Author();
                if (unverifiedAuthor.ClaimedAuthor.EmailAddress != null)
                {
                    claimedAuthor.EmailAddress = unverifiedAuthor.ClaimedAuthor.EmailAddress;
                }

                authorResult.Error = new SignatureVerificationError
                {
                    ClaimedAuthor = claimedAuthor,
                };

                // TODO change message to be a DriveError
                authorResult.Error.Message = unverifiedAuthor.Exception.FlattenMessage();

                if (unverifiedAuthor.Exception.Reason is { } reason)
                {
                    authorResult.Error.Reason = reason.ToInterop();
                }
            }

            return authorResult;
        }
    }

    extension(SdkFailureReason reason)
    {
        public ProtoFailureReason ToInterop()
        {
            return reason switch
            {
                SdkFailureReason.NotSigned => ProtoFailureReason.NotSigned,
                SdkFailureReason.VerificationKeysUnavailable => ProtoFailureReason.VerificationKeysUnavailable,
                SdkFailureReason.NoVerificationKeys => ProtoFailureReason.NoVerificationKeys,
                SdkFailureReason.InvalidSignature => ProtoFailureReason.InvalidSignature,
                SdkFailureReason.VerificationError => ProtoFailureReason.VerificationError,
                SdkFailureReason.DecryptionFailed => ProtoFailureReason.DecryptionFailed,
                _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown reason"),
            };
        }
    }

    extension(Nodes.Membership membership)
    {
        public Membership ToInterop()
        {
            return new Membership
            {
                Role = (MemberRole)(int)membership.Role,
                InviteTime = membership.InviteTime.ToUniversalTime().ToTimestamp(),
                SharedBy = membership.SharedBy.ToInterop(),
            };
        }
    }

    extension(Nodes.OwnedBy? ownedBy)
    {
        public OwnedBy ToInterop()
        {
            if (ownedBy is null)
            {
                return new OwnedBy();
            }

            var result = new OwnedBy();
            if (ownedBy.EmailAddress != null)
            {
                result.Email = ownedBy.EmailAddress;
            }

            if (ownedBy.OrganizationName != null)
            {
                result.Organization = ownedBy.OrganizationName;
            }

            return result;
        }
    }

    extension(Result<string, Exception> result)
    {
        public StringResult ToInterop()
        {
            var stringResult = new StringResult();
            if (result.TryGetValueElseError(out var value, out var error))
            {
                stringResult.Value = value;
            }
            else
            {
                stringResult.Error = error.ToInterop();
            }

            return stringResult;
        }
    }

    private static NodeResultPair ToNodeResultPair(NodeUid nodeUid, Result<Exception> result)
    {
        var pair = new NodeResultPair
        {
            NodeUid = nodeUid.ToString(),
        };

        if (result.TryGetError(out var exception))
        {
            pair.Error = exception.ToProtoError(InteropDriveErrorConverter.SetDomainAndCodes);
        }

        return pair;
    }
}
