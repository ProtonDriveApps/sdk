using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Cryptography.Implementation;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// Exports and imports secrets, in the JSON that earlier versions of the SDK wrote: nodes and shares written by earlier versions are
/// read as they are, and earlier versions read what is written here. The keys are imported as the earlier versions imported them, inside a
/// guard, so that bytes that cannot be read are a miss and never an exception. The serialized bytes are passed through the secrets protector under
/// a label, the entry key.
/// </summary>
internal sealed class SecretsExporter(ISecretsProtector secretsProtector)
{
    private const byte NonAeadKeyPacketVersion = 3;
    private const byte AeadKeyPacketVersion = 6;

    // Every session key was always imported as AES-256, whatever the size of its token, and the library does not validate it.
    private const int SessionKeyTokenLength = 32;

    // This version knows no format version: a node that carries one was written by a later format.
    private const string FormatVersionProperty = "formatVersion";

    private static readonly JsonTypeInfo<ReadOnlyMemory<byte>> ShareKeyTypeInfo =
        JsonMetadataServices.CreateValueInfo<ReadOnlyMemory<byte>>(SecretsSerializerContext.Default.Options, JsonMetadataServices.ReadOnlyMemoryByteConverter);

    /// <summary>
    /// The version token of the serialized form that <see cref="Export(ReadOnlySpan{char}, ShareSecrets)"/> and
    /// <see cref="Export(ReadOnlySpan{char}, FileOrFolderSecrets)"/> produce before any protection, or null if it is the form that earlier
    /// versions wrote. It changes when that form changes in a way that earlier versions cannot read. Once it gives a token, it never returns
    /// to null.
    /// </summary>
    public static string? ExportFormatVersion => null;

    /// <summary>
    /// The version token of the protected form that the secrets protector gives.
    /// </summary>
    public string ProtectorFormatVersion => secretsProtector.FormatVersion;

    // A serialized share is a JSON string, the base64 of the unlocked key bytes, which is how the serializer writes a memory of bytes.
    public ReadOnlyMemory<byte> Export(ReadOnlySpan<char> label, ShareSecrets secrets)
    {
        return secretsProtector.Protect(label, JsonSerializer.SerializeToUtf8Bytes(secrets.Key.ToBytes(), ShareKeyTypeInfo));
    }

    public ReadOnlyMemory<byte> Export(ReadOnlySpan<char> label, FileOrFolderSecrets secrets)
    {
        SerializedNodeDto dto;

        if (secrets.FileOrFolder.TryGetFirstElseSecond(out var fileSecrets, out var folderSecrets))
        {
            dto = new SerializedFileDto
            {
                ParentUid = secrets.ParentUid,
                Key = fileSecrets.Node.Key?.ToBytes(),
                PassphraseSessionKey = ExportSessionKey(fileSecrets.Node.PassphraseSessionKey),
                NameSessionKey = ExportSessionKey(fileSecrets.Node.NameSessionKey),
                PassphraseForAnonymousMove = fileSecrets.Node.PassphraseForAnonymousMove,
                ContentKey = ExportSessionKey(fileSecrets.ContentKey),
            };
        }
        else
        {
            dto = new SerializedFolderDto
            {
                ParentUid = secrets.ParentUid,
                Key = folderSecrets.Node.Key?.ToBytes(),
                PassphraseSessionKey = ExportSessionKey(folderSecrets.Node.PassphraseSessionKey),
                NameSessionKey = ExportSessionKey(folderSecrets.Node.NameSessionKey),
                PassphraseForAnonymousMove = folderSecrets.Node.PassphraseForAnonymousMove,
                HashKey = folderSecrets.HashKey,
            };
        }

        return secretsProtector.Protect(label, JsonSerializer.SerializeToUtf8Bytes(dto, SecretsSerializerContext.Default.SerializedNodeDto));
    }

    /// <summary>
    /// Imports the secrets of a share back from what <see cref="Export(ReadOnlySpan{char}, ShareSecrets)"/> produced. Bytes that cannot be
    /// unprotected or read are an error, never an exception.
    /// </summary>
    public Result<ShareSecrets, SecretsImportError> ImportShare(ReadOnlySpan<char> label, ReadOnlyMemory<byte> bytes)
    {
        if (!secretsProtector.TryUnprotect(label, bytes, out var data))
        {
            return SecretsImportError.DecryptionFailed;
        }

        return ParseShare(data.Span) is { } secrets
            ? secrets
            : SecretsImportError.UnreadableContent;
    }

    /// <summary>
    /// Imports the entry of a node back from what <see cref="Export(ReadOnlySpan{char}, FileOrFolderSecrets)"/> produced. Bytes that cannot be
    /// unprotected or read are an error, never an exception.
    /// </summary>
    public Result<FileOrFolderSecrets, SecretsImportError> ImportNode(ReadOnlySpan<char> label, ReadOnlyMemory<byte> bytes)
    {
        if (!secretsProtector.TryUnprotect(label, bytes, out var data))
        {
            return SecretsImportError.DecryptionFailed;
        }

        return ParseNode(data.Span) is { } secrets
            ? secrets
            : SecretsImportError.UnreadableContent;
    }

    private static ShareSecrets? ParseShare(ReadOnlySpan<byte> bytes)
    {
        ReadOnlyMemory<byte> keyBytes;

        try
        {
            keyBytes = JsonSerializer.Deserialize(bytes, ShareKeyTypeInfo);
        }
        catch (Exception e) when (IsUnreadableJson(e))
        {
            return null;
        }

        if (!TryImportKey(keyBytes, out var key) || key is null)
        {
            return null;
        }

        return new ShareSecrets(key.Value);
    }

    private static FileOrFolderSecrets? ParseNode(ReadOnlySpan<byte> bytes)
    {
        SerializedNodeDto? dto;

        try
        {
            dto = JsonSerializer.Deserialize(bytes, SecretsSerializerContext.Default.SerializedNodeDto);
        }
        catch (Exception e) when (IsUnreadableJson(e))
        {
            return null;
        }

        if (dto is null
            || (dto.ExtensionData?.ContainsKey(FormatVersionProperty) ?? false)
            || !TryImportKey(dto.Key, out var key)
            || !TryImportSessionKey(dto.PassphraseSessionKey, out var passphraseSessionKey)
            || !TryImportSessionKey(dto.NameSessionKey, out var nameSessionKey))
        {
            return null;
        }

        var nodeSecrets = new NodeSecrets(key, passphraseSessionKey, nameSessionKey, dto.PassphraseForAnonymousMove);

        switch (dto)
        {
            case SerializedFolderDto folder:
                return new FileOrFolderSecrets(dto.ParentUid, new FolderSecrets(nodeSecrets, folder.HashKey));

            case SerializedFileDto file:
                if (!TryImportSessionKey(file.ContentKey, out var contentKey))
                {
                    return null;
                }

                return new FileOrFolderSecrets(dto.ParentUid, new FileSecrets(nodeSecrets, contentKey));

            default:
                return null;
        }
    }

    private static bool IsUnreadableJson(Exception exception)
    {
        return exception is JsonException or NotSupportedException or FormatException or InvalidOperationException or ArgumentException;
    }

    private static ReadOnlyMemory<byte>? ExportSessionKey(PgpSessionKey? key)
    {
        if (key is null)
        {
            return null;
        }

        var token = key.Value.Export();
        var bytes = new byte[token.Length + 1];
        bytes[0] = key.Value.IsAead() ? AeadKeyPacketVersion : NonAeadKeyPacketVersion;
        token.CopyTo(bytes, 1);

        return bytes;
    }

    // A key that is absent is not a failure, but a key that is present and cannot be imported is: the whole node is unreadable.
    private static bool TryImportKey(ReadOnlyMemory<byte>? bytes, out PgpPrivateKey? key)
    {
        key = null;

        if (bytes is null)
        {
            return true;
        }

        try
        {
            key = PgpPrivateKey.Import(bytes.Value.Span);
        }
        catch (PgpException)
        {
            return false;
        }

        return true;
    }

    private static bool TryImportSessionKey(ReadOnlyMemory<byte>? memory, out PgpSessionKey? key)
    {
        key = null;

        if (memory is not { } bytes)
        {
            return true;
        }

        var span = bytes.Span;

        if (span.Length != SessionKeyTokenLength + 1)
        {
            return false;
        }

        var token = span[1..];

        try
        {
            switch (span[0])
            {
                case AeadKeyPacketVersion:
                    key = PgpSessionKey.ImportForAead(token, SymmetricCipher.Aes256);
                    return true;

                case NonAeadKeyPacketVersion:
                    key = PgpSessionKey.Import(token, SymmetricCipher.Aes256);
                    return true;

                default:
                    return false;
            }
        }
        catch (PgpException)
        {
            return false;
        }
    }
}
