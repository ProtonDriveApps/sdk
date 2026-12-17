using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes.Download;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal readonly struct LinkDecryptionOutput
{
    public required Result<PhasedDecryptionOutput<ReadOnlyMemory<byte>>, NodeMetadataDecryptionException> Passphrase { get; init; }
    public required AuthorKeys NodeAuthorKeys { get; init; }
    public required Result<PgpPrivateKey, NodeMetadataDecryptionException> NodeKey { get; init; }

    /// <summary>
    /// Why the key could not be decrypted (the passphrase, then the unlocking of the node key), or null if it could.
    /// </summary>
    public NodeMetadataDecryptionException? KeyDecryptionException => NodeKey.TryGetError(out var exception) ? exception : null;

    /// <summary>
    /// The session key of the name, which is none when the name could not be decrypted.
    /// </summary>
    public required PgpSessionKey? NameSessionKey { get; init; }

    public required Result<ReadOnlyMemory<byte>, NodeMetadataDecryptionException> Name { get; init; }
    public required Result<Author, UnverifiedAuthor> NameAuthor { get; init; }
}
