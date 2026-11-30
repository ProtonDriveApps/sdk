using System.Text.Json;
using System.Text.Json.Serialization;
using Proton.Sdk.Cryptography;

namespace Proton.Sdk.Serialization;

/// <summary>
/// Reads and writes an armored block as the JSON string of its armored text. The text is copied as it is: nothing is decoded, parsed or
/// checked.
/// </summary>
/// <typeparam name="T">The type of the armored block.</typeparam>
public sealed class PgpArmoredBlockJsonConverter<T> : JsonConverter<T>
    where T : IPgpArmoredBlock<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Unexpected token type '{reader.TokenType}' when converting to {typeof(T).Name}, expected '{nameof(JsonTokenType.String)}'");
        }

        if (reader.HasUnescapedValueSpan)
        {
            return T.Create(reader.ValueSpan.ToArray());
        }

        var unescapedValue = new byte[reader.GetValueLength()];
        var unescapedValueLength = reader.CopyString(unescapedValue);

        return T.Create(unescapedValue.AsMemory(0, unescapedValueLength));
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ArmoredText.Span);
    }
}
