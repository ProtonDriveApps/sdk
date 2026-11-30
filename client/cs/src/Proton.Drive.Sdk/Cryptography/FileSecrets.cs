using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets of a file node.
/// </summary>
/// <param name="node">The secrets that every node has.</param>
/// <param name="contentKey">The session key of the content of the file.</param>
internal readonly struct FileSecrets(NodeSecrets node, PgpSessionKey? contentKey)
{
    public NodeSecrets Node { get; } = node;

    public PgpSessionKey? ContentKey { get; } = contentKey;

    public static implicit operator NodeSecrets(FileSecrets secrets) => secrets.Node;
}
