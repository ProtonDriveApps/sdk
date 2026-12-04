using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Serialization;
using Proton.Drive.Sdk.Volumes;
using Proton.Sdk.Api.Http;

namespace Proton.Drive.Sdk.Api.Folders;

internal sealed class FoldersApiClient(HttpClient httpClient) : IFoldersApiClient
{
    private readonly HttpClient _httpClient = httpClient;

    public async ValueTask<FolderChildrenResponse> GetChildrenAsync(VolumeId volumeId, LinkId linkId, LinkId? anchorId, CancellationToken cancellationToken)
    {
        var query = anchorId is not null ? $"?AnchorID={anchorId}" : string.Empty;

        return await _httpClient
            .Expecting(DriveApiSerializerContext.Default.FolderChildrenResponse)
            .GetAsync($"v2/volumes/{volumeId}/folders/{linkId}/children{query}", cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<FolderCreationResponse> CreateFolderAsync(
        VolumeId volumeId,
        FolderCreationRequest request,
        CancellationToken cancellationToken)
    {
        return await _httpClient
            .Expecting(DriveApiSerializerContext.Default.FolderCreationResponse, DriveApiSerializerContext.Default.DetailedApiResponse)
            .PostAsync($"v2/volumes/{volumeId}/folders", request, DriveApiSerializerContext.Default.FolderCreationRequest, cancellationToken)
            .ConfigureAwait(false);
    }
}
