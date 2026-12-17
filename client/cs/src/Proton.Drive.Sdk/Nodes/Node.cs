using System.Text.Json.Serialization;
using Proton.Drive.Sdk.Events;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

public abstract record Node
{
    public required NodeUid Uid { get; init; }

    public required NodeUid? ParentUid { get; init; }

    [JsonIgnore]
    public DriveEventScopeId TreeEventScopeId => new(Uid.VolumeId);

    public required Result<string, Exception> Name { get; init; }

    public required DateTime CreationTime { get; init; }

    public DateTime? TrashTime { get; init; }

    public required Result<Author, UnverifiedAuthor> NameAuthor { get; init; }

    public required Result<Author, UnverifiedAuthor> KeyAuthor { get; init; }

    public required OwnedBy OwnedBy { get; init; }

    public required bool IsShared { get; init; }

    public required bool IsSharedByUrl { get; init; }

    public required MemberRole DirectRole { get; init; }

    public Membership? Membership { get; init; }

    public required IReadOnlyList<Exception> Errors { get; init; }

    /// <summary>The ID of the share this node is shared with; null when it is not shared.</summary>
    /// <remarks>Only exists for backward compatibility with the old Drive client setup.</remarks>
    internal string? DeprecatedShareId { get; init; }
}
