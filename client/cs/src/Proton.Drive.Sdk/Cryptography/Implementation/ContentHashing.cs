using System.Security.Cryptography;
using Proton.Sdk.Serialization;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Hashes the SHA-1 digest of the content of a file with the hash key of its parent folder, as the API expects it.
/// </summary>
internal static class ContentHashing
{
    public static byte[] HashContentDigest(ReadOnlyMemory<byte> contentDigest, ReadOnlySpan<byte> parentFolderHashKey)
    {
        Span<byte> hexBuffer = stackalloc byte[contentDigest.Length * 2];

        var hexString = contentDigest.Span.ToHexStringLower(hexBuffer);

        return HMACSHA256.HashData(parentFolderHashKey, hexString);
    }
}
