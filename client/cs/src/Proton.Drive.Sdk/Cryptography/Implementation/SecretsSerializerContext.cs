using System.Text.Json.Serialization;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SerializedNodeDto))]
internal sealed partial class SecretsSerializerContext : JsonSerializerContext;
