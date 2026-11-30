using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a folder, or an album, in a parent folder, prepared before the API request that creates it: what the
/// request carries, and the secrets to keep once the folder exists.
/// </summary>
internal readonly struct FolderCreationPayload
{
    public required NodeCreationPayload Node { get; init; }

    public required PgpArmoredMessage HashKey { get; init; }

    public required PgpArmoredMessage? ExtendedAttributes { get; init; }

    public required FolderSecrets Secrets { get; init; }
}
