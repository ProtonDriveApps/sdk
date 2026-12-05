using System.Text.Json.Serialization;
using Proton.Sdk.Api;

namespace Proton.Drive.Sdk.Api.Files;

internal sealed class RevisionThumbnailListResponse : ApiResponse
{
    [JsonPropertyName("Thumbnails")]
    public required IReadOnlyList<RevisionThumbnailBlock> Blocks { get; init; }

    [JsonPropertyName("Errors")]
    public required IReadOnlyList<RevisionThumbnailError> Errors { get; init; }
}
