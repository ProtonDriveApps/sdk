using System.Text.Json.Serialization;

namespace Proton.Drive.Sdk.Api.Files;

internal sealed class RevisionThumbnailBlock
{
    [JsonPropertyName("RevisionID")]
    public required RevisionId RevisionId { get; init; }

    [JsonPropertyName("BareURL")]
    public required string BareUrl { get; init; }

    public required string Token { get; init; }
}
