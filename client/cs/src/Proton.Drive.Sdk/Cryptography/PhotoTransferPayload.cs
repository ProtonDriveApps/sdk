using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of transferring one photo to a folder, prepared before the API request that transfers it: the name, encrypted
/// for the target folder, the passphrase session key wrapped for it, and the hashes of the name and of the content.
/// </summary>
internal readonly struct PhotoTransferPayload
{
    public required PgpArmoredMessage Name { get; init; }

    public required ReadOnlyMemory<byte> NameHashDigest { get; init; }

    public required ReadOnlyMemory<byte> ContentHash { get; init; }

    public required PgpArmoredMessage Passphrase { get; init; }

    /// <summary>
    /// The signature of the passphrase, which only a photo that was signed anonymously has.
    /// </summary>
    public PgpArmoredSignature? PassphraseSignature { get; init; }
}
