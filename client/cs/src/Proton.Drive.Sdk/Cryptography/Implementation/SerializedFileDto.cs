namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal sealed class SerializedFileDto : SerializedNodeDto
{
    public required ReadOnlyMemory<byte>? ContentKey { get; init; }
}
