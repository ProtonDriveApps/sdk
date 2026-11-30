using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptography of shares.
/// </summary>
internal interface IShareCryptography
{
    /// <summary>
    /// Unlocks the key of a share with the passphrase that the keys of the membership address can decrypt, and verifies the signature of
    /// the passphrase against the keys of the creator of the share. A signature that does not verify does not fail the decryption: it is
    /// the verification outcome of the result. A passphrase that cannot be decrypted, or that does not unlock the key, throws.
    /// </summary>
    /// <param name="lockedKey">The key of the share, as the API returns it.</param>
    /// <param name="passphrase">The passphrase of the key, encrypted for the membership address.</param>
    /// <param name="passphraseSignature">The detached signature of the passphrase, as the API returns it.</param>
    /// <param name="decryptionKeys">The keys of the membership address, which decrypt the passphrase.</param>
    /// <param name="creatorKeys">The keys of the creator of the share, which verify the signature of the passphrase.</param>
    DecryptedShare DecryptShare(
        PgpArmoredSecretKey lockedKey,
        PgpArmoredMessage passphrase,
        PgpArmoredSignature passphraseSignature,
        AddressDecryptionKeys decryptionKeys,
        AuthorKeys creatorKeys);
}
