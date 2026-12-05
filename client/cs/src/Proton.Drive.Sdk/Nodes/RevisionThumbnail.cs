using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// The thumbnail of a revision, or the reason it could not be obtained.
/// </summary>
/// <param name="RevisionUid">The UID of the revision.</param>
/// <param name="Result">
/// The decrypted thumbnail data, or the exception that caused the failure: a <see cref="ThumbnailNotFoundException"/> when no thumbnail is
/// available for the revision.
/// </param>
public sealed record RevisionThumbnail(
    RevisionUid RevisionUid,
    Result<ReadOnlyMemory<byte>, Exception> Result);
