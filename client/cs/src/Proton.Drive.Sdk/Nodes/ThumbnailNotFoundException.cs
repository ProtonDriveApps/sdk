using Proton.Drive.Sdk.Api;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// No thumbnail is available for the revision, whatever the cause: the revision has no thumbnail of the requested type, it does not exist,
/// or the caller cannot read it.
/// </summary>
public sealed class ThumbnailNotFoundException : ValidationException
{
    public ThumbnailNotFoundException()
        : this(revisionUid: null)
    {
    }

    public ThumbnailNotFoundException(string? message)
        : this(message, innerException: null)
    {
    }

    public ThumbnailNotFoundException(string? message, Exception? innerException)
        : this(revisionUid: null, message, innerException)
    {
    }

    internal ThumbnailNotFoundException(RevisionUid? revisionUid, string? message = null, Exception? innerException = null)
        : base(message ?? "Thumbnail not found", innerException, DriveApiResponseCodes.DoesNotExist)
    {
        RevisionUid = revisionUid;
    }

    public RevisionUid? RevisionUid { get; }
}
