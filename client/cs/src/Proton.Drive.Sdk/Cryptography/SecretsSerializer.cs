using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Cryptography.Implementation;
using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// Serializes and deserializes secrets, in the JSON that earlier versions of the SDK wrote: nodes and shares written by earlier versions are
/// read as they are, and earlier versions read what is written here. The keys are imported as the earlier versions imported them, inside a
/// guard, so that bytes that cannot be read are a miss and never an exception. The bytes contain secrets: they must only be stored where
/// secrets are protected.
/// </summary>
internal static class SecretsSerializer
{
    /// <summary>
    /// The version of the serialized form that <see cref="Serialize(ShareSecrets)"/> and <see cref="Serialize(FileOrFolderSecrets)"/> produce. It
    /// changes when that form changes in a way that earlier versions cannot read.
    /// </summary>
    public const string FormatVersion = "obj:1.ser:1";

    private const byte NonAeadKeyPacketVersion = 3;
    private const byte AeadKeyPacketVersion = 6;

    // Every session key was always imported as AES-256, whatever the size of its token, and the library does not validate it.
    private const int SessionKeyTokenLength = 32;

    // This version knows no format version: a node that carries one was written by a later format.
    private const string FormatVersionProperty = "formatVersion";

    private static readonly JsonTypeInfo<ReadOnlyMemory<byte>> ShareKeyTypeInfo =
        JsonMetadataServices.CreateValueInfo<ReadOnlyMemory<byte>>(SecretsSerializerContext.Default.Options, JsonMetadataServices.ReadOnlyMemoryByteConverter);

    // A serialized share is a JSON string, the base64 of the unlocked key bytes, which is how the serializer writes a memory of bytes.
    public static byte[] Serialize(ShareSecrets secrets)
    {
        return JsonSerializer.SerializeToUtf8Bytes(secrets.Key.ToBytes(), ShareKeyTypeInfo);
    }

    public static byte[] Serialize(FileOrFolderSecrets secrets)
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

        return JsonSerializer.SerializeToUtf8Bytes(dto, SecretsSerializerContext.Default.SerializedNodeDto);
    }

    /// <summary>
    /// Reads the secrets of a share back from what <see cref="Serialize(ShareSecrets)"/> produced.
    /// </summary>
    /// <returns>The secrets, or null if the bytes cannot be read, whatever the reason.</returns>
    public static ShareSecrets? DeserializeShare(ReadOnlySpan<byte> bytes)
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

    /// <summary>
    /// Reads the entry of a node back from what <see cref="Serialize(FileOrFolderSecrets)"/> produced.
    /// </summary>
    /// <returns>The entry of the node, or null if the bytes cannot be read, whatever the reason.</returns>
    public static FileOrFolderSecrets? DeserializeNode(ReadOnlySpan<byte> bytes)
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
