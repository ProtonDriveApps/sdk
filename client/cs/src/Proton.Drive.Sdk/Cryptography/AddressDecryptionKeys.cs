using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The private keys of an address, which decrypt what is encrypted for the address. They are obtained from the account client, which owns
/// them: whoever holds them does not dispose of them. They are neither serialized nor cached.
/// </summary>
/// <param name="keys">The private keys of the address.</param>
internal readonly struct AddressDecryptionKeys(IReadOnlyList<PgpPrivateKey> keys)
{
    public IReadOnlyList<PgpPrivateKey> Keys { get; } = keys;
}
