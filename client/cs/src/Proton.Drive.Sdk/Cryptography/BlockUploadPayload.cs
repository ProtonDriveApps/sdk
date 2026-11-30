using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of uploading one content block, prepared before the API request that uploads it: the encrypted block, its
/// digest, and its encrypted signature. Whoever receives the payload disposes the encrypted stream.
/// </summary>
internal readonly struct BlockUploadPayload
{
    public required Stream EncryptedContentStream { get; init; }

    public required byte[] Sha256Digest { get; init; }

    public required PgpArmoredMessage EncryptedSignature { get; init; }
}
