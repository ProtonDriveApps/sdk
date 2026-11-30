using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets of a share.
/// </summary>
/// <param name="key">The unlocked key of the share.</param>
internal readonly struct ShareSecrets(PgpPrivateKey key)
{
    public PgpPrivateKey Key { get; } = key;
}
