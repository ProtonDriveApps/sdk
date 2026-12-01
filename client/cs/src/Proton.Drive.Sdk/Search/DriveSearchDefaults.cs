namespace Proton.Drive.Sdk.Search;

internal static class DriveSearchDefaults
{
    internal const nuint EngineBatchSize = 50;

    internal const string IndexStoreKeyPrefix = BinaryKeyValueSearchIndexStore.DefaultKeyPrefix;

    internal const string ExtractIndexStoreKeyPrefix = "search-extract";
}
