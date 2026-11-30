using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of committing a revision, prepared before the API request that commits it: the encrypted extended attributes,
/// the signature of the manifest of the blocks and, for a photo, the hash of the content.
/// </summary>
internal readonly struct RevisionCommitPayload
{
    public required PgpArmoredMessage ExtendedAttributes { get; init; }

    public required PgpArmoredSignature ManifestSignature { get; init; }

    /// <summary>
    /// The hash of the SHA-1 digest of the content with the hash key of the parent folder, which only a photo has.
    /// </summary>
    public ReadOnlyMemory<byte>? PhotoContentHash { get; init; }
}
