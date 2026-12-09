namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// The kinds of existing photos that count as duplicates of a queried photo. The caller chooses them for each lookup,
/// and each <see cref="PhotoDuplicateMatch"/> case has the name of the kind it reports.
/// </summary>
public enum PhotoDuplicateMatchType
{
    /// <summary>
    /// Active photos and unfinished uploads. An active photo needs the same name and the same content. An unfinished upload needs
    /// only the same name, so its content is not compared.
    /// </summary>
    Timeline = 1,

    /// <summary>Trashed and deleted photos. A match needs the same name and the same content.</summary>
    Removed = 2,
}
