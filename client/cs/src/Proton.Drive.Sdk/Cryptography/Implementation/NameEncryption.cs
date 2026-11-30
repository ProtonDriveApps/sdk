using System.Security.Cryptography;
using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Encrypts the name of a node for its parent and hashes it with the hash key of the parent, as the API expects them. The name is given
/// as the bytes that the encryption and the hash take: the format of the text is not the concern of this class.
/// </summary>
internal static class NameEncryption
{
    public static ArraySegment<byte> Encrypt(ReadOnlySpan<byte> name, PgpPrivateKey parentKey, PgpSessionKey nameSessionKey, PgpPrivateKey signingKey)
    {
        return PgpEncrypter.EncryptAndSign(
            name,
            new EncryptionSecrets(parentKey, nameSessionKey),
            signingKey,
            aeadStreamingChunkLength: DriveCryptography.AeadStreamingChunkLength);
    }

    public static void EncryptAndHash(
        ReadOnlySpan<byte> name,
        PgpPrivateKey parentFolderKey,
        ReadOnlySpan<byte> parentFolderHashKey,
        PgpSessionKey nameSessionKey,
        PgpPrivateKey signingKey,
        out ArraySegment<byte> encryptedName,
        out ArraySegment<byte> nameHashDigest)
    {
        encryptedName = Encrypt(name, parentFolderKey, nameSessionKey, signingKey);

        nameHashDigest = HashName(name, parentFolderHashKey);
    }

    public static byte[] HashName(ReadOnlySpan<byte> name, ReadOnlySpan<byte> parentFolderHashKey)
    {
        return HMACSHA256.HashData(parentFolderHashKey, name);
    }
}
