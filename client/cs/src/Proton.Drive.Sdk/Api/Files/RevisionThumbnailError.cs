using System.Text.Json.Serialization;

namespace Proton.Drive.Sdk.Api.Files;

internal sealed class RevisionThumbnailError
{
    [JsonPropertyName("RevisionID")]
    public required RevisionId RevisionId { get; init; }

    [JsonPropertyName("Error")]
    public required string Error { get; init; }

    [JsonPropertyName("Code")]
    public required int Code { get; init; }
}
