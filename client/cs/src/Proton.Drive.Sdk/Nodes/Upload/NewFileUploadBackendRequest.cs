using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Volumes;

namespace Proton.Drive.Sdk.Nodes.Upload;

internal sealed record NewFileUploadBackendRequest(
    long IntendedUploadSize,
    IEnumerable<Thumbnail> Thumbnails,
    bool ContentCanSeek,
    VolumeId ParentVolumeId,
    FileCreationRequest FileCreationRequest,
    FileOrFolderSecrets FileSecrets,
    RevisionDraftSecrets DraftSecrets,
    Address MembershipAddress,
    Func<FileCreationRequest, FileOrFolderSecrets, CancellationToken, ValueTask<RevisionUid>> CreateDraftAsync,
    Func<RevisionUid, CancellationToken, ValueTask> DeleteDraftAsync);
