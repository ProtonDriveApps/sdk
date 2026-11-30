using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// The secrets of a file or of a folder, plus the identifier of the node's parent. The part that files and folders share is in
/// <see cref="NodeSecrets"/>. Unlike the secrets kinds in <c>Cryptography</c>, this is a business-side record whose members business code
/// reads. The cache's memory tier holds these instances, never bytes.
/// </summary>
/// <param name="ParentUid">The identifier of the parent of the node, if it has one.</param>
/// <param name="FileOrFolder">The secrets of the node: a file's or a folder's.</param>
internal sealed record FileOrFolderSecrets(NodeUid? ParentUid, Either<FileSecrets, FolderSecrets> FileOrFolder)
{
    /// <summary>
    /// The secrets that every node has, whether it is a file or a folder.
    /// </summary>
    public NodeSecrets NodeSecrets => FileOrFolder.TryGetFirstElseSecond(out var fileSecrets, out var folderSecrets) ? fileSecrets : folderSecrets;
}
