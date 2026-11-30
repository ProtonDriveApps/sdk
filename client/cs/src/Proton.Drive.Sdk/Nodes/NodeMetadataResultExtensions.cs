using Proton.Drive.Sdk.Api.Links;
using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes;

internal static class NodeMetadataResultExtensions
{
    extension(NodeMetadata metadata)
    {
        public Node GetNodeOrThrow()
        {
            return metadata.TryGetFileElseFolder(out var fileNode, out _, out var folderNode, out _) ? fileNode : folderNode;
        }

        public FolderNode GetFolderNodeOrThrow()
        {
            return !metadata.TryGetFileElseFolder(out var fileNode, out _, out var folderNode, out _)
                ? folderNode
                : throw new InvalidNodeTypeException(fileNode.Uid, LinkType.File);
        }

        public FolderSecrets GetFolderSecretsOrThrow()
        {
            return !metadata.TryGetFileElseFolder(out var fileNode, out _, out _, out var folderSecrets)
                ? folderSecrets
                : throw new InvalidNodeTypeException(fileNode.Uid, LinkType.File);
        }

        public FileSecrets GetFileSecretsOrThrow()
        {
            return metadata.TryGetFileElseFolder(out _, out var fileSecrets, out var folderNode, out _)
                ? fileSecrets
                : throw new InvalidNodeTypeException(folderNode.Uid, LinkType.Folder);
        }
    }
}
