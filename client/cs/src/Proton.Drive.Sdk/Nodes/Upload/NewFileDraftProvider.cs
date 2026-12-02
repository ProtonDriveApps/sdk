using System.Runtime.ExceptionServices;
using Proton.Drive.Sdk.Api;
using Proton.Drive.Sdk.Api.Files;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes.Upload;

internal sealed class NewFileDraftProvider : IRevisionDraftProvider
{
    private const int MaxNumberOfDraftCreationAttempts = 3;

    private readonly ProtonDriveClient _client;
    private readonly NodeUid _parentUid;
    private readonly string _name;
    private readonly string _mediaType;
    private readonly bool _overrideExistingDraftByOtherClient;

    internal NewFileDraftProvider(
        ProtonDriveClient client,
        NodeUid parentUid,
        string name,
        string mediaType,
        bool overrideExistingDraftByOtherClient)
    {
        _client = client;
        _parentUid = parentUid;
        _name = name;
        _mediaType = mediaType;
        _overrideExistingDraftByOtherClient = overrideExistingDraftByOtherClient;
    }

    public async ValueTask<RevisionDraft> GetDraftAsync(
        long intendedUploadSize,
        IEnumerable<Thumbnail> thumbnails,
        bool contentCanSeek,
        bool allowSmallUpload,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(intendedUploadSize);

        var parentSecrets = await FolderOperations.GetSecretsToCreateChildAsync(_client, _parentUid, cancellationToken).ConfigureAwait(false);

        var membershipAddress = await NodeOperations.GetMembershipAddressAsync(_client, _parentUid, cancellationToken).ConfigureAwait(false);

        var signingKey = await _client.AccountKeyProvider.GetAddressSigningKeyAsync(membershipAddress.Id, cancellationToken).ConfigureAwait(false);

        var fileCreationPayload = _client.Cryptography.Revision.PrepareFileCreation(parentSecrets, NodeNameEncoding.GetBytes(_name), signingKey);

        var request = new FileCreationRequest
        {
            ClientUid = _client.Uid,
            Name = fileCreationPayload.Node.Name,
            NameHashDigest = fileCreationPayload.Node.NameHashDigest,
            ParentLinkId = _parentUid.LinkId,
            Passphrase = fileCreationPayload.Node.Passphrase,
            PassphraseSignature = fileCreationPayload.Node.PassphraseSignature,
            SignatureEmailAddress = membershipAddress.EmailAddress,
            Key = fileCreationPayload.Node.Key,
            MediaType = _mediaType,
            ContentKeyPacket = fileCreationPayload.ContentKeyPacket,
            ContentKeySignature = fileCreationPayload.ContentKeySignature,
            IntendedUploadSize = intendedUploadSize,
        };

        var uploadBackendRequest = new NewFileUploadBackendRequest(
            intendedUploadSize,
            thumbnails,
            contentCanSeek,
            _parentUid.VolumeId,
            request,
            new FileOrFolderSecrets(_parentUid, fileCreationPayload.FileSecrets),
            fileCreationPayload.DraftSecrets,
            membershipAddress,
            CreateDraftAsync,
            DeleteDraftAsync);

        var uploadBackend = await _client.RevisionUploadBackendFactory.GetBackendForAsync(
            uploadBackendRequest,
            allowSmallUpload,
            cancellationToken).ConfigureAwait(false);

        return new RevisionDraft(
            fileCreationPayload.DraftSecrets,
            membershipAddress,
            uploadBackend,
            intendedUploadSize,
            _client.Telemetry.GetLogger("New file draft"),
            _client.Cryptography.Revision.CreateRevisionPlaintextHash())
        {
            IsForNewFile = true,
        };
    }

    private async ValueTask<RevisionUid> CreateDraftAsync(
        FileCreationRequest request,
        FileOrFolderSecrets fileSecrets,
        CancellationToken cancellationToken)
    {
        var remainingNumberOfAttempts = MaxNumberOfDraftCreationAttempts;

        RevisionUid? result = null;

        while (result is null)
        {
            try
            {
                var response = await _client.Api.Files.CreateFileAsync(_parentUid.VolumeId, request, cancellationToken).ConfigureAwait(false);

                var draftNodeUid = new NodeUid(_parentUid.VolumeId, response.Identifiers.LinkId);
                var draftRevisionUid = new RevisionUid(draftNodeUid, response.Identifiers.RevisionId);

                await _client.Cache.SetNodeAsync(draftNodeUid, fileSecrets, cancellationToken).ConfigureAwait(false);

                result = draftRevisionUid;
            }
            catch (ProtonApiException<DetailedApiResponse> e)
                when (RevisionConflict.FromErrorResponse(e.Response) is { LinkId: { } conflictingLinkId, RevisionId: null, DraftRevisionId: not null } conflict
                    && (conflict.DraftClientUid == _client.Uid || _overrideExistingDraftByOtherClient)
                    && remainingNumberOfAttempts-- > 0)
            {
                var conflictingNodeUid = new NodeUid(_parentUid.VolumeId, conflictingLinkId);

                var deletionResults = await NodeOperations.DeleteDraftAsync(_client, [conflictingNodeUid], cancellationToken).ConfigureAwait(false);

                if (!deletionResults.TryGetValue(conflictingNodeUid, out var deletionResult))
                {
                    throw new ProtonApiException("Missing deletion result in response");
                }

                if (deletionResult.TryGetError(out var deletionException)
                    && deletionException is not ProtonApiException { Code: DriveApiResponseCodes.DoesNotExist })
                {
                    ExceptionDispatchInfo.Throw(deletionException);
                }
            }
            catch (ProtonApiException<DetailedApiResponse> e) when (e.Code is DriveApiResponseCodes.AlreadyExists)
            {
                throw new NodeWithSameNameExistsException(_parentUid.VolumeId, e);
            }
        }

        return result.Value;
    }

    private async ValueTask DeleteDraftAsync(RevisionUid revisionUid, CancellationToken cancellationToken)
    {
        await _client.Api.Links.DeleteMultipleAsync(revisionUid.NodeUid.VolumeId, [revisionUid.NodeUid.LinkId], cancellationToken).ConfigureAwait(false);
    }
}
