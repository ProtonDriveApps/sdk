namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class SerializedFolderDto : SerializedNodeDto
{
    public required ReadOnlyMemory<byte>? HashKey { get; init; }
}
