using Proton.Sdk.Caching;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropSecondLevelCache
{
    /// <summary>
    /// Checks that the message, if there is one, has both members, before anything is opened.
    /// </summary>
    public static void EnsureComplete(SecondLevelCacheConfiguration? message)
    {
        if (message is null)
        {
            return;
        }

        if (!message.HasCachePath)
        {
            throw new ArgumentException("second_level_cache has no cache_path.");
        }

        if (!message.HasSecretsEncryptionKey)
        {
            throw new ArgumentException("second_level_cache has no secrets_encryption_key.");
        }
    }

    public static Sdk.SecondLevelCacheConfiguration? Open(SecondLevelCacheConfiguration? message)
    {
        return message is null
            ? null
            : new Sdk.SecondLevelCacheConfiguration(SqliteCacheRepository.OpenFile(message.CachePath), message.SecretsEncryptionKey.Memory);
    }

    public static void Close(Sdk.SecondLevelCacheConfiguration? configuration)
    {
        (configuration?.Repository as IDisposable)?.Dispose();
    }
}
