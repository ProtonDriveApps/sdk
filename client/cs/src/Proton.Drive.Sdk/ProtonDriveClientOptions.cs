namespace Proton.Drive.Sdk;

/// <summary>
/// The optional settings of a Drive or Photos client.
/// </summary>
/// <param name="Uid">Stable identifier of the application.</param>
/// <param name="BindingsLanguage">Short label for the language of the bindings layer, if any.</param>
/// <param name="DefaultApiTimeoutSecondsOverride">Overrides the HTTP timeout of the default Drive API client.</param>
/// <param name="StorageApiTimeoutSecondsOverride">Overrides the HTTP timeout of the storage API client.</param>
/// <param name="DegreeOfBlockTransferParallelismOverride">Overrides the number of concurrent block transfers.</param>
/// <param name="FirstLevelCacheMaxEntryCountOverride">
/// Overrides the maximum number of entries in the in-memory first-level cache of a Drive client. Must be at least 1. Not used by the Photos client.
/// </param>
/// <param name="SecondLevelCache">
/// The second-level cache of the client, read when an entry is not in its in-memory first-level cache. When not set, nothing
/// is stored outside memory.
/// </param>
public partial record struct ProtonDriveClientOptions(
    string? Uid = null,
    string? BindingsLanguage = null,
    int? DefaultApiTimeoutSecondsOverride = null,
    int? StorageApiTimeoutSecondsOverride = null,
    int? DegreeOfBlockTransferParallelismOverride = null,
    int? FirstLevelCacheMaxEntryCountOverride = null,
    SecondLevelCacheConfiguration? SecondLevelCache = null);
