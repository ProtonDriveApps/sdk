using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a file draft in a parent folder, prepared before the API request that creates it: what the request
/// carries, the secrets of the new file to keep once it exists, and the secrets that the upload of the draft needs.
/// </summary>
internal readonly struct FileCreationPayload
{
    public required NodeCreationPayload Node { get; init; }

    public required ReadOnlyMemory<byte> ContentKeyPacket { get; init; }

    public required PgpArmoredSignature ContentKeySignature { get; init; }

    /// <summary>
    /// The secrets of the new file, which are never sent and which the cache keeps.
    /// </summary>
    public required FileSecrets FileSecrets { get; init; }

    /// <summary>
    /// The secrets that the upload of the draft needs, which are neither serialized nor cached.
    /// </summary>
    public required RevisionDraftSecrets DraftSecrets { get; init; }
}
