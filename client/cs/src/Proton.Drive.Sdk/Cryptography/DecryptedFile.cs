using Proton.Drive.Sdk.Nodes.Download;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography;

internal readonly struct DecryptedFile
{
    public required DecryptedLink Link { get; init; }

    /// <summary>
    /// Why the content key could not be decrypted, or null if it could.
    /// </summary>
    public required NodeMetadataDecryptionException? ContentKeyDecryptionException { get; init; }

    /// <summary>
    /// The decrypted extended attributes of the active revision, as the bytes that were encrypted: none if the revision has none, or why
    /// they could not be decrypted.
    /// </summary>
    public required Result<ReadOnlyMemory<byte>?, NodeMetadataDecryptionException> ExtendedAttributes { get; init; }

    /// <summary>
    /// The verification of who wrote the content, from the extended attributes of the active revision.
    /// </summary>
    public required Result<Author, UnverifiedAuthor> ContentAuthor { get; init; }

    public required FileSecrets Secrets { get; init; }
}
