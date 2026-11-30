using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// What the API request that creates a node in a parent folder carries of the node itself, whatever its kind: its name encrypted for the
/// parent folder with the lookup hash of the name, its key, and its passphrase with the signature of the passphrase.
/// </summary>
internal readonly struct NodeCreationPayload
{
    public required PgpArmoredMessage Name { get; init; }

    public required ReadOnlyMemory<byte> NameHashDigest { get; init; }

    public required PgpArmoredSecretKey Key { get; init; }

    public required PgpArmoredMessage Passphrase { get; init; }

    public required PgpArmoredSignature PassphraseSignature { get; init; }
}
