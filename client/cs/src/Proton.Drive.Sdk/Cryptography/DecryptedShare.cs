using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// What decrypting a share gives: the verification of who wrote its passphrase, and its secrets.
/// </summary>
internal readonly struct DecryptedShare
{
    /// <summary>
    /// The verification of the creator of the share against the signature of the passphrase of the share.
    /// </summary>
    public required Result<Author, SignatureVerificationError> KeyAuthor { get; init; }

    /// <summary>
    /// The secrets of the share.
    /// </summary>
    public required ShareSecrets Secrets { get; init; }
}
