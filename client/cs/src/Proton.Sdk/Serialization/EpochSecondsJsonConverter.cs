using System.Text.Json;
using System.Text.Json.Serialization;

namespace Proton.Sdk.Serialization;

public sealed class EpochSecondsJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var number = reader.GetInt64();
        return DateTimeOffset.FromUnixTimeSeconds(number).UtcDateTime;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utcValue = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        writer.WriteNumberValue(new DateTimeOffset(utcValue).ToUnixTimeSeconds());
    }
}
