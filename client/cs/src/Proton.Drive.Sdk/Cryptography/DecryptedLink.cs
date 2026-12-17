using Proton.Drive.Sdk.Nodes.Download;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// What every node has once decrypted: its name, its key and who wrote them.
/// </summary>
internal readonly struct DecryptedLink
{
    /// <summary>
    /// The name of the node, or why it could not be decrypted.
    /// </summary>
    public required Result<ReadOnlyMemory<byte>, NodeMetadataDecryptionException> Name { get; init; }

    /// <summary>
    /// The verification of who wrote the name.
    /// </summary>
    public required Result<Author, UnverifiedAuthor> NameAuthor { get; init; }

    /// <summary>
    /// Why the key of the node could not be decrypted (its passphrase, or the unlocking of the node key), or null if it could.
    /// </summary>
    public required NodeMetadataDecryptionException? KeyDecryptionException { get; init; }

    /// <summary>
    /// The verification of who wrote the key of the node, with what depends on it.
    /// </summary>
    public required Result<Author, UnverifiedAuthor> KeyAuthor { get; init; }

    /// <summary>
    /// The verification of who invited the user to the share. It is null exactly when no membership was given to the decryption.
    /// </summary>
    public required Result<Author, UnverifiedAuthor>? InvitationAuthor { get; init; }
}
