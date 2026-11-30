using Microsoft.IO;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of uploading one thumbnail, prepared before the API request that uploads it: the encrypted thumbnail and its
/// digest. Whoever receives the payload disposes the encrypted stream.
/// </summary>
internal readonly struct ThumbnailUploadPayload
{
    public required RecyclableMemoryStream EncryptedThumbnailStream { get; init; }

    public required byte[] Sha256Digest { get; init; }
}
