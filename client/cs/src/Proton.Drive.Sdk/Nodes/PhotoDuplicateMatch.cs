namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// A remote photo that is a duplicate of a queried photo. The case is the <see cref="PhotoDuplicateMatchType"/> of the photo.
/// </summary>
public abstract record PhotoDuplicateMatch
{
    /// <summary>
    /// An active photo with the same name and content, or an unfinished upload with the same name. An unfinished upload is still
    /// in progress, or it failed and was left behind. The caller decides what to do with it, for example skip, wait or replace it.
    /// </summary>
    /// <param name="NodeUid">The UID of the photo.</param>
    /// <param name="IsUnfinishedUpload">Whether the photo is an unfinished upload, which matches on its name alone.</param>
    /// <param name="ClientUid">
    /// The UID of the client that started the unfinished upload. It is null for an active photo, and when that client did not set one.
    /// The caller compares it with its own client UID to know whether it started the upload.
    /// </param>
    public sealed record Timeline(NodeUid NodeUid, bool IsUnfinishedUpload, string? ClientUid) : PhotoDuplicateMatch;

    /// <summary>A trashed or deleted photo with the same name and content.</summary>
    /// <param name="NodeUid">The UID of the photo, or null when the photo is deleted.</param>
    public sealed record Removed(NodeUid? NodeUid) : PhotoDuplicateMatch;
}
