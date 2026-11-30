using System.Text.Json;
using System.Text.Json.Serialization;
using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// The JSON of a serialized node, as earlier versions of the SDK wrote it. The members, their names, their order and the discriminator are
/// a contract with what was already written and with the previous versions of the SDK.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SerializedFileDto), typeDiscriminator: "file")]
[JsonDerivedType(typeof(SerializedFolderDto), typeDiscriminator: "folder")]
internal class SerializedNodeDto
{
    public required NodeUid? ParentUid { get; init; }

    // The unlocked bytes of the private key.
    public required ReadOnlyMemory<byte>? Key { get; init; }

    // The version byte of the key packet, then the exported token.
    public required ReadOnlyMemory<byte>? PassphraseSessionKey { get; init; }

    public required ReadOnlyMemory<byte>? NameSessionKey { get; init; }

    [JsonPropertyName("passphrase")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReadOnlyMemory<byte>? PassphraseForAnonymousMove { get; init; }

    // Whatever else the JSON carries: all that matters is whether it carries a format version.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
