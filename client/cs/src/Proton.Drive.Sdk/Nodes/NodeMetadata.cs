using System.Diagnostics.CodeAnalysis;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes;

internal readonly struct NodeMetadata
{
    private readonly Either<(FileNode Node, FileSecrets Secrets), (FolderNode Node, FolderSecrets Secrets)> _nodeAndSecrets;

    public NodeMetadata(FileNode node, FileSecrets secrets, ShareId? membershipShareId, ReadOnlyMemory<byte> nameHashDigest)
    {
        _nodeAndSecrets = (node, secrets);
        MembershipShareId = membershipShareId;
        NameHashDigest = nameHashDigest;
    }

    public NodeMetadata(FolderNode node, FolderSecrets secrets, ShareId? membershipShareId, ReadOnlyMemory<byte> nameHashDigest)
    {
        _nodeAndSecrets = (node, secrets);
        MembershipShareId = membershipShareId;
        NameHashDigest = nameHashDigest;
    }

    public Node Node
    {
        get
        {
            return _nodeAndSecrets.TryGetFirstElseSecond(out var file, out var folder) ? file.Node : folder.Node;
        }
    }

    /// <summary>
    /// The secrets of the node and the identifier of its parent.
    /// </summary>
    public FileOrFolderSecrets Secrets
    {
        get
        {
            Either<FileSecrets, FolderSecrets> fileOrFolder = _nodeAndSecrets.TryGetFirstElseSecond(out var file, out var folder)
                ? file.Secrets
                : folder.Secrets;

            return new FileOrFolderSecrets(ParentUid, fileOrFolder);
        }
    }

    public NodeUid? ParentUid
    {
        get
        {
            return Node.ParentUid;
        }
    }

    public ShareId? MembershipShareId { get; }
    public ReadOnlyMemory<byte> NameHashDigest { get; }

    public static NodeMetadata FromFile(FileMetadata m) => new(m.Node, m.Secrets, m.MembershipShareId, m.NameHashDigest);
    public static NodeMetadata FromFolder(FolderMetadata m) => new(m.Node, m.Secrets, m.MembershipShareId, m.NameHashDigest);

    public bool TryGetFileElseFolder(
        [MaybeNullWhen(false)] out FileNode fileNode,
        out FileSecrets fileSecrets,
        [MaybeNullWhen(true)] out FolderNode folderNode,
        out FolderSecrets folderSecrets)
    {
        if (!_nodeAndSecrets.TryGetFirstElseSecond(out var file, out var folder))
        {
            (folderNode, folderSecrets) = folder;
            fileNode = null;

            // The secrets of the branch that is not taken are never used.
            fileSecrets = default;
            return false;
        }

        (fileNode, fileSecrets) = file;
        folderNode = null;

        // The secrets of the branch that is not taken are never used.
        folderSecrets = default;
        return true;
    }

    public void Deconstruct(out Node node, out FileOrFolderSecrets secrets, out ShareId? membershipShareId, out ReadOnlyMemory<byte> nameHashDigest)
    {
        node = Node;
        secrets = Secrets;
        membershipShareId = MembershipShareId;
        nameHashDigest = NameHashDigest;
    }
}
