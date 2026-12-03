using System.Security.Cryptography;
using System.Text;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// Protects data with the key of the application, under a label: a value cannot be unprotected under another label. The protected form is the
/// salt, the ciphertext and the authentication tag, in that order. The key is copied: the caller may reuse its buffer.
/// </summary>
/// <param name="key">The key of the application. It cannot be empty.</param>
/// <exception cref="ArgumentException">The key is empty.</exception>
internal sealed class SecretsProtector(ReadOnlyMemory<byte> key) : ISecretsProtector
{
    private const int IvByteCount = 12;
    private const int SaltByteCount = 16;
    private const int TagByteCount = 16;
    private const int KeyByteCount = 32;

    private const int MaxStackAllocatedInfoByteCount = 256;

    // The mention of the cache repository in this value is kept for compatibility: the key of every stored entry derives from it.
    private static readonly byte[] DerivationInfoPrefix = "Drive.EncryptedCacheRepository"u8.ToArray();

    private readonly byte[] _key = key.IsEmpty ? throw new ArgumentException("The key cannot be empty.", nameof(key)) : key.ToArray();

    /// <summary>
    /// The version of the protected form. It changes when that form changes in a way that earlier versions cannot read.
    /// </summary>
    public string FormatVersion => "enc:1";

    public ReadOnlyMemory<byte> Protect(ReadOnlySpan<char> label, ReadOnlyMemory<byte> data)
    {
        var dataBytes = data.Span;
        var result = new byte[SaltByteCount + dataBytes.Length + TagByteCount];

        var salt = result.AsSpan(0, SaltByteCount);
        var ciphertext = result.AsSpan(SaltByteCount, dataBytes.Length);
        var tag = result.AsSpan(SaltByteCount + dataBytes.Length, TagByteCount);

        RandomNumberGenerator.Fill(salt);

        Span<byte> derivedMaterial = stackalloc byte[KeyByteCount + IvByteCount];
        DeriveMaterial(label, salt, derivedMaterial);
        var derivedKey = derivedMaterial[..KeyByteCount];

        try
        {
            using var aesGcm = new AesGcm(derivedKey, TagByteCount);
            aesGcm.Encrypt(derivedMaterial[KeyByteCount..], dataBytes, ciphertext, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedMaterial);
        }

        return result;
    }

    /// <summary>
    /// Gives back the data that a value was protected from.
    /// </summary>
    /// <returns>
    /// False if the value cannot be unprotected with this key under this label: the authentication tag does not match, which happens when the
    /// key is not the one that protected it or when the value was altered or moved, or the bytes are too short to hold a salt and a tag.
    /// Any other failure is an exception.
    /// </returns>
    public bool TryUnprotect(ReadOnlySpan<char> label, ReadOnlyMemory<byte> protectedData, out ReadOnlyMemory<byte> data)
    {
        data = ReadOnlyMemory<byte>.Empty;

        var protectedBytes = protectedData.Span;

        if (protectedBytes.Length < SaltByteCount + TagByteCount)
        {
            return false;
        }

        var salt = protectedBytes[..SaltByteCount];
        var ciphertext = protectedBytes[SaltByteCount..^TagByteCount];
        var tag = protectedBytes[^TagByteCount..];

        Span<byte> derivedMaterial = stackalloc byte[KeyByteCount + IvByteCount];
        DeriveMaterial(label, salt, derivedMaterial);
        var derivedKey = derivedMaterial[..KeyByteCount];

        var unprotected = new byte[ciphertext.Length];

        try
        {
            using var aesGcm = new AesGcm(derivedKey, TagByteCount);
            aesGcm.Decrypt(derivedMaterial[KeyByteCount..], ciphertext, tag, unprotected);
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedMaterial);
        }

        data = unprotected;

        return true;
    }

    // The derived material is the AES key followed by the initialization vector. The info is the prefix followed by the label as UTF-8.
    private void DeriveMaterial(ReadOnlySpan<char> label, ReadOnlySpan<byte> salt, Span<byte> derivedMaterial)
    {
        var infoByteCount = DerivationInfoPrefix.Length + Encoding.UTF8.GetByteCount(label);

        var info = infoByteCount <= MaxStackAllocatedInfoByteCount ? stackalloc byte[infoByteCount] : new byte[infoByteCount];
        DerivationInfoPrefix.CopyTo(info);
        Encoding.UTF8.GetBytes(label, info[DerivationInfoPrefix.Length..]);

        HKDF.DeriveKey(HashAlgorithmName.SHA256, _key, derivedMaterial, salt, info);
    }
}
