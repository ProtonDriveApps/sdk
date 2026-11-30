using System.Text.Json;
using Proton.Drive.Sdk.Api.Files;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Serialization;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Reads the extended attributes that the cryptography layer decrypted: their format is JSON, which is not the concern of that layer.
/// </summary>
internal static class ExtendedAttributesReader
{
    /// <summary>
    /// Reads decrypted extended attributes, keeping the decryption error as it is when they could not be decrypted.
    /// </summary>
    /// <param name="decryptedExtendedAttributes">The decrypted extended attributes: their bytes, none if there are none, or the decryption error.</param>
    /// <returns>The attributes, none if there are none, or why they could not be decrypted or read.</returns>
    public static Result<ExtendedAttributes?, ProtonDriveError> Read(Result<ReadOnlyMemory<byte>?, DecryptionError> decryptedExtendedAttributes)
    {
        if (!decryptedExtendedAttributes.TryGetValueElseError(out var serializedExtendedAttributes, out var decryptionError))
        {
            return decryptionError;
        }

        if (serializedExtendedAttributes is not { } json)
        {
            return Result<ExtendedAttributes?, ProtonDriveError>.Success(null);
        }

        try
        {
            return JsonSerializer.Deserialize(json.Span, DriveApiSerializerContext.Default.ExtendedAttributes);
        }
        catch (JsonException e)
        {
            return new ExtendedAttributesDeserializationError(e.ToEnrichedProtonDriveError(json));
        }
        catch (Exception e)
        {
            return new ProtonDriveError("Could not read item's metadata", e.ToProtonDriveError());
        }
    }
}
