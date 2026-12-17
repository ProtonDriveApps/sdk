using Proton.Drive.Sdk.Nodes.Download;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography;

internal readonly struct DecryptedFolder
{
    public required DecryptedLink Link { get; init; }

    /// <summary>
    /// Why the hash key could not be decrypted, or null if it could.
    /// </summary>
    public required NodeMetadataDecryptionException? HashKeyDecryptionException { get; init; }

    /// <summary>
    /// The decrypted extended attributes of the folder, as the bytes that were encrypted: none if the folder has none, or why they could not
    /// be decrypted.
    /// </summary>
    public required Result<ReadOnlyMemory<byte>?, NodeMetadataDecryptionException> ExtendedAttributes { get; init; }

    public required FolderSecrets Secrets { get; init; }
}
