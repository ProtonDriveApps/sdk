namespace Proton.Drive.Sdk.Nodes.Download;

public sealed class NodeMetadataDecryptionException : Exception
{
    public NodeMetadataDecryptionException()
    {
    }

    public NodeMetadataDecryptionException(string message)
        : base(message)
    {
    }

    public NodeMetadataDecryptionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    internal NodeMetadataDecryptionException(NodeMetadataPart part, Exception innerException)
        : base(GetMessage(part), innerException)
    {
        Part = part;
    }

    internal NodeMetadataPart Part { get; }

    private static string GetMessage(NodeMetadataPart part)
    {
        return part switch
        {
            NodeMetadataPart.Key => "Key decryption failed",
            NodeMetadataPart.Passphrase => "Passphrase decryption failed",
            NodeMetadataPart.Name => "Name decryption failed",
            NodeMetadataPart.ExtendedAttributes => "Extended attributes decryption failed",
            NodeMetadataPart.ContentKey => "Content key decryption failed",
            NodeMetadataPart.HashKey => "Hash key decryption failed",
            NodeMetadataPart.BlockSignature => "Block signature decryption failed",
            NodeMetadataPart.Thumbnail => "Thumbnail decryption failed",
            _ => throw new ArgumentOutOfRangeException(nameof(part), part, "Unknown part"),
        };
    }
}
