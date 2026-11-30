using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal readonly struct LinkDecryptionOutput
{
    public required Result<PhasedDecryptionOutput<ReadOnlyMemory<byte>>, DecryptionError> Passphrase { get; init; }
    public required AuthorKeys NodeAuthorKeys { get; init; }
    public required Result<PgpPrivateKey, DecryptionError> NodeKey { get; init; }

    /// <summary>
    /// Why the key could not be decrypted (the passphrase, then the unlocking of the node key), or null if it could.
    /// </summary>
    public DecryptionError? KeyDecryptionError => NodeKey.TryGetError(out var error) ? error : null;

    /// <summary>
    /// The session key of the name, which is none when the name could not be decrypted.
    /// </summary>
    public required PgpSessionKey? NameSessionKey { get; init; }

    public required Result<ReadOnlyMemory<byte>, DecryptionError> Name { get; init; }
    public required Result<Author, SignatureVerificationError> NameAuthor { get; init; }
}
