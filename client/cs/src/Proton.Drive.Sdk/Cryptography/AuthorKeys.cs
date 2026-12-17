using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The claimed author of some data, with the public keys that can verify that claim, or the error that the retrieval of the keys ended
/// with. The keys are obtained from the account client, which owns them: whoever holds them does not dispose of them. They are neither
/// serialized nor cached.
/// </summary>
/// <param name="author">The claimed author: an email address, or anonymous.</param>
/// <param name="keys">The public keys of the author, which are none for an anonymous author or when their retrieval failed.</param>
/// <param name="fetchException">The error of the retrieval of the keys, if it failed.</param>
internal readonly struct AuthorKeys(Author author, IReadOnlyList<PgpPublicKey> keys, Exception? fetchException = null)
{
    public Author Author { get; } = author;

    public IReadOnlyList<PgpPublicKey> Keys { get; } = keys;

    public Exception? FetchException { get; } = fetchException;
}
