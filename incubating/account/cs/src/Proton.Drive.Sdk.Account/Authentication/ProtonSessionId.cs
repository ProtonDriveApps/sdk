using System.Text.Json.Serialization;
using Proton.Sdk.Serialization;

namespace Proton.Drive.Sdk.Account.Authentication;

[JsonConverter(typeof(StrongIdJsonConverter<ProtonSessionId>))]
public readonly record struct ProtonSessionId : IStrongId<ProtonSessionId>
{
    private readonly string? _value;

    internal ProtonSessionId(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);

        _value = value;
    }

    public static explicit operator ProtonSessionId(string value)
    {
        return new ProtonSessionId(value);
    }

    public override string ToString()
    {
        return !string.IsNullOrEmpty(_value) ? _value : throw new InvalidOperationException("ID is not initialized");
    }
}
