using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that decrypt a node whose parent is a share or a folder: the key of the parent, which decrypts the name and passphrase
/// of the node. A share always has its key, so the secrets of a share convert to these, and a folder gives them through the check that
/// it has a key. They are neither serialized nor cached.
/// </summary>
/// <param name="parentKey">The key of the share or of the folder.</param>
internal readonly struct NodeDecryptionSecrets(PgpPrivateKey parentKey)
{
    public PgpPrivateKey ParentKey { get; } = parentKey;

    public static implicit operator NodeDecryptionSecrets(ShareSecrets secrets) => new(secrets.Key);
}
