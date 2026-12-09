namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// The outcome of looking up a single queried photo, streamed one per query as soon as it is known.
/// </summary>
/// <param name="QueryId">The <see cref="PhotoDuplicateQuery.QueryId"/> of the queried photo.</param>
/// <param name="Status">Whether the photo is a duplicate, is not one, or could not be looked up.</param>
/// <param name="Matches">
/// Every remote photo that is a duplicate of the queried photo, among the requested <see cref="PhotoDuplicateMatchType"/> values.
/// Not empty when <paramref name="Status"/> is <see cref="PhotoDuplicateStatus.Duplicate"/>, empty otherwise.
/// </param>
/// <param name="Error">Set only when <paramref name="Status"/> is <see cref="PhotoDuplicateStatus.Error"/>.</param>
public readonly record struct PhotoDuplicateResult(
    string QueryId,
    PhotoDuplicateStatus Status,
    IReadOnlyList<PhotoDuplicateMatch> Matches,
    Exception? Error);
