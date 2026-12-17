using System.Text.Json;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Drive.Sdk.Serialization;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Reads the extended attributes that the cryptography layer decrypted: their format is JSON, which is not the concern of that layer.
/// </summary>
internal static class ExtendedAttributesReader
{
    private const string ReadFailedMessage = "Could not read item's extended attributes";

    /// <summary>
    /// Reads decrypted extended attributes, keeping the decryption exception as it is when they could not be decrypted.
    /// </summary>
    /// <param name="decryptedExtendedAttributes">The decrypted extended attributes: their bytes, none if there are none, or the decryption exception.</param>
    /// <returns>The attributes, none if there are none, or why they could not be decrypted or read.</returns>
    public static Result<ExtendedAttributes?, Exception> Read(Result<ReadOnlyMemory<byte>?, NodeMetadataDecryptionException> decryptedExtendedAttributes)
    {
        if (!decryptedExtendedAttributes.TryGetValueElseError(out var serializedExtendedAttributes, out var decryptionException))
        {
            return decryptionException;
        }

        if (serializedExtendedAttributes is not { } json)
        {
            return Result<ExtendedAttributes?, Exception>.Success(null);
        }

        try
        {
            return JsonSerializer.Deserialize(json.Span, DriveApiSerializerContext.Default.ExtendedAttributes);
        }
        catch (JsonException e)
        {
            var tokenDescription = e.GetActualTokenDescription(json);

            return new DataIntegrityException(tokenDescription is null ? ReadFailedMessage : $"{ReadFailedMessage}. {tokenDescription}", e);
        }
        catch (Exception e)
        {
            return new ProtonDriveException(ReadFailedMessage, e);
        }
    }
}
