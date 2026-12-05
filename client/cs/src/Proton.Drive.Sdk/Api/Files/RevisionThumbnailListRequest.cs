using System.Text.Json.Serialization;

namespace Proton.Drive.Sdk.Api.Files;

internal struct RevisionThumbnailListRequest
{
    [JsonPropertyName("RevisionIDs")]
    public required IEnumerable<RevisionId> RevisionIds { get; init; }

    public required ThumbnailType Type { get; init; }
}
