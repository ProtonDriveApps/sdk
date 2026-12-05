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
