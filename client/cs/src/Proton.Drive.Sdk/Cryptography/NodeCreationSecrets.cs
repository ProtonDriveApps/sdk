using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that create a node in a folder, or hold a renamed or moved one: the key of the folder, which encrypts the name and the
/// passphrase of the node, and its hash key, which hashes the name. They are neither serialized nor cached.
/// </summary>
/// <param name="folderKey">The key of the folder node.</param>
/// <param name="hashKey">The key that hashes the names of the children of the folder.</param>
internal readonly struct NodeCreationSecrets(PgpPrivateKey folderKey, ReadOnlyMemory<byte> hashKey)
{
    public PgpPrivateKey FolderKey { get; } = folderKey;

    public ReadOnlyMemory<byte> HashKey { get; } = hashKey;
}
