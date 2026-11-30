namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets of a folder node.
/// </summary>
/// <param name="node">The secrets that every node has.</param>
/// <param name="hashKey">The key that hashes the names of the children of the folder.</param>
internal readonly struct FolderSecrets(NodeSecrets node, ReadOnlyMemory<byte>? hashKey)
{
    public NodeSecrets Node { get; } = node;

    public ReadOnlyMemory<byte>? HashKey { get; } = hashKey;

    public static implicit operator NodeSecrets(FolderSecrets secrets) => secrets.Node;
}
