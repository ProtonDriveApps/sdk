using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The primary key of an address, which signs what the user creates. It is obtained from the account client, which owns it: whoever holds it
/// does not dispose of it. It is neither serialized nor cached.
/// </summary>
/// <param name="key">The primary private key of the address.</param>
internal readonly struct AddressSigningKey(PgpPrivateKey key)
{
    public PgpPrivateKey Key { get; } = key;
}
