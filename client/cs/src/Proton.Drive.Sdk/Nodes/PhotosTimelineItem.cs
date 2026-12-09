using System.Text;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// An item of the photos timeline.
/// </summary>
/// <param name="Uid">The UID of the photo.</param>
/// <param name="CaptureTime">The time at which the photo was captured.</param>
public sealed record PhotosTimelineItem(NodeUid Uid, DateTime CaptureTime)
{
    /// <summary>
    /// The UID of the active revision of the photo, which can be used to enumerate its thumbnails.
    /// </summary>
    public RevisionUid ActiveRevisionUid { get; init; }

    /// <summary>
    /// The tags of the photo, or <see langword="null"/> when the service did not return them, which means they are unknown, not absent.
    /// Tags this version does not know are left out.
    /// </summary>
    public IReadOnlyList<PhotoTag>? Tags { get; init; }

    public bool Equals(PhotosTimelineItem? other)
    {
        if (other is null)
        {
            return false;
        }

        return Uid.Equals(other.Uid)
            && CaptureTime.Equals(other.CaptureTime)
            && ActiveRevisionUid.Equals(other.ActiveRevisionUid)
            && TagsEqual(Tags, other.Tags);
    }

    public override int GetHashCode()
    {
        var hashCode = default(HashCode);

        hashCode.Add(Uid);
        hashCode.Add(CaptureTime);
        hashCode.Add(ActiveRevisionUid);
        hashCode.Add(Tags?.Count ?? -1);

        foreach (var tag in Tags ?? [])
        {
            hashCode.Add(tag);
        }

        return hashCode.ToHashCode();
    }

    private static bool TagsEqual(IReadOnlyList<PhotoTag>? tags, IReadOnlyList<PhotoTag>? otherTags)
    {
        if (tags is null || otherTags is null)
        {
            return tags is null && otherTags is null;
        }

        return tags.SequenceEqual(otherTags);
    }

    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Uid = ").Append(Uid).Append(", CaptureTime = ").Append(CaptureTime);

        if (ActiveRevisionUid != default)
        {
            builder.Append(", ActiveRevisionUid = ").Append(ActiveRevisionUid);
        }

        return true;
    }
}
