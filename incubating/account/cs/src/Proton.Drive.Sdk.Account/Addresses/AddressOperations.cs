using CommunityToolkit.HighPerformance;
using Microsoft.Extensions.Logging;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Account.Api.Addresses;
using Proton.Drive.Sdk.Account.Api.Keys;
using Proton.Sdk.Api;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Account.Addresses;

internal static class AddressOperations
{
    public static async ValueTask<Address> GetCurrentUserDefaultAddressAsync(ProtonAccountClient client, CancellationToken cancellationToken)
    {
        var defaultAddressId = await client.Cache.Entities.TryGetCurrentUserDefaultAddressIdAsync(cancellationToken).ConfigureAwait(false);

        if (defaultAddressId is not null)
        {
            return await GetAddressAsync(client, defaultAddressId.Value, cancellationToken).ConfigureAwait(false);
        }

        var addressListResponse = await client.Api.Addresses.GetAddressesAsync(cancellationToken).ConfigureAwait(false);

        if (addressListResponse.Addresses.Count == 0)
        {
            throw new ProtonApiException("User has no address");
        }

        await CacheAddressesFromListResponseAsync(client, addressListResponse, cancellationToken).ConfigureAwait(false);

        defaultAddressId = addressListResponse.Addresses[0].Id;

        await client.Cache.Entities.SetCurrentUserDefaultAddressIdAsync(defaultAddressId.Value, cancellationToken).ConfigureAwait(false);

        return await GetAddressAsync(client, defaultAddressId.Value, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<Address> GetAddressAsync(ProtonAccountClient client, AddressId addressId, CancellationToken cancellationToken)
    {
        var address = await client.Cache.Entities.TryGetAddressAsync(addressId, cancellationToken).ConfigureAwait(false);

        if (address is null)
        {
            var userKeys = await client.GetUserKeysAsync(cancellationToken).ConfigureAwait(false);

            var response = await client.Api.Addresses.GetAddressAsync(addressId, cancellationToken).ConfigureAwait(false);

            address = await ConvertFromDtoAsync(client, response.Address, userKeys, cancellationToken).ConfigureAwait(false);

            await client.Cache.Entities.SetAddressAsync(address, cancellationToken).ConfigureAwait(false);
        }

        return address;
    }

    public static async ValueTask<IReadOnlyList<PgpPrivateKey>> GetAddressPrivateKeysAsync(
        ProtonAccountClient client,
        AddressId addressId,
        CancellationToken cancellationToken)
    {
        var addressKeys = await client.Cache.Secrets.TryGetAddressKeysAsync(addressId, cancellationToken).ConfigureAwait(false);

        if (addressKeys is null)
        {
            await GetAddressAsync(client, addressId, cancellationToken).ConfigureAwait(false);

            addressKeys = await client.Cache.Secrets.TryGetAddressKeysAsync(addressId, cancellationToken).ConfigureAwait(false);

            if (addressKeys is null)
            {
                throw new ProtonApiException($"Could not get address keys for address {addressId}");
            }
        }

        return addressKeys;
    }

    public static async ValueTask<PgpPrivateKey> GetAddressPrimaryPrivateKeyAsync(
        ProtonAccountClient client,
        AddressId addressId,
        CancellationToken cancellationToken)
    {
        var address = await GetAddressAsync(client, addressId, cancellationToken).ConfigureAwait(false);

        var addressKeys = await GetAddressPrivateKeysAsync(client, addressId, cancellationToken).ConfigureAwait(false);

        return addressKeys[address.PrimaryKeyIndex];
    }

    public static async ValueTask<IReadOnlyList<PgpPublicKey>> GetPublicKeysAsync(
        ProtonAccountClient client,
        string emailAddress,
        CancellationToken cancellationToken)
    {
        if (!client.Cache.PublicKeys.TryGetPublicKeys(emailAddress, out var cachedPublicKeys))
        {
            try
            {
                var publicKeysResponse = await client.Api.Keys.GetActivePublicKeysAsync(emailAddress, cancellationToken).ConfigureAwait(false);

                var entries = publicKeysResponse.Address.Keys;
                var publicKeys = new List<PgpPublicKey>(entries.Count);

                for (var position = 0; position < entries.Count; ++position)
                {
                    var entry = entries[position];

                    if (!entry.Status.HasFlag(PublicKeyStatus.IsNotCompromised))
                    {
                        continue;
                    }

                    try
                    {
                        publicKeys.Add(entry.PublicKey.Decode());
                    }
                    catch (PgpException e)
                    {
                        client.Logger.LogWarning(e, "Failed to decode public key at position {Position} of address {EmailAddress}", position, emailAddress);
                    }
                }

                client.Cache.PublicKeys.SetPublicKeys(emailAddress, publicKeys);

                cachedPublicKeys = publicKeys;
            }
            catch (ProtonApiException e) when (e.Code is ApiResponseCodes.AddressMissing or ApiResponseCodes.DomainExternal)
            {
                client.Logger.LogError(e, "Unknown address {EmailAddress}", emailAddress);

                cachedPublicKeys = [];
            }
        }

        return cachedPublicKeys;
    }

    private static async ValueTask CacheAddressesFromListResponseAsync(
        ProtonAccountClient client,
        AddressListResponse addressListResponse,
        CancellationToken cancellationToken)
    {
        var userKeys = await client.GetUserKeysAsync(cancellationToken).ConfigureAwait(false);

        foreach (var dto in addressListResponse.Addresses)
        {
            try
            {
                var address = await ConvertFromDtoAsync(client, dto, userKeys, cancellationToken).ConfigureAwait(false);

                await client.Cache.Entities.SetAddressAsync(address, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                client.Logger.LogError(e, "Failed to load address {AddressId}", dto.Id);
            }
        }
    }

    private static async ValueTask<Address> ConvertFromDtoAsync(
        ProtonAccountClient client,
        AddressDto dto,
        IReadOnlyList<PgpPrivateKey> userKeys,
        CancellationToken cancellationToken)
    {
        int? primaryKeyIndex = null;

        var keys = new List<AddressKey>(dto.Keys.Count);
        var unlockedKeys = new List<PgpPrivateKey>(dto.Keys.Count);
        var keyIndex = 0;

        foreach (var keyDto in dto.Keys)
        {
            if (!keyDto.IsActive)
            {
                continue;
            }

            try
            {
                PgpPrivateKey unlockedKey;

                if (keyDto is { Token: not null, Signature: not null })
                {
                    var passphrase = GetAddressKeyTokenPassphrase(keyDto.Token.Value, keyDto.Signature.Value, userKeys);
                    unlockedKey = keyDto.PrivateKey.Decode().Unlock(passphrase.Span);
                }
                else
                {
                    var passphrase = await client.Cache.SessionSecrets.TryGetAccountKeyPassphraseAsync(
                        keyDto.Id.ToString(),
                        cancellationToken).ConfigureAwait(false);

                    if (passphrase is null)
                    {
                        client.Logger.LogWarning("No passphrase found for address key {UserKeyId}", keyDto.Id);
                        continue;
                    }

                    unlockedKey = keyDto.PrivateKey.Decode().Unlock(passphrase.Value.Span);
                }

                unlockedKeys.Add(unlockedKey);
            }
            catch (Exception ex)
            {
                client.Logger.LogWarning(ex, "Failed to import and unlock address key {UserKeyId}", keyDto.Id);
                continue;
            }

            var key = new AddressKey(
                dto.Id,
                keyDto.Id,
                keyDto.IsPrimary,
                keyDto.IsActive,
                (keyDto.Capabilities & AddressKeyCapabilities.IsAllowedForEncryption) != 0,
                (keyDto.Capabilities & AddressKeyCapabilities.IsAllowedForSignatureVerification) != 0);

            keys.Add(key);

            if (primaryKeyIndex is null && keyDto.IsPrimary)
            {
                primaryKeyIndex = keyIndex;
            }

            ++keyIndex;
        }

        if (primaryKeyIndex is null)
        {
            throw new ProtonApiException($"Address {dto.Id} has no primary key");
        }

        await client.Cache.Secrets.SetAddressKeysAsync(dto.Id, unlockedKeys, cancellationToken).ConfigureAwait(false);

        return new Address(dto.Id, dto.Order, dto.Email, dto.Status, keys.AsReadOnly(), primaryKeyIndex.Value);
    }

    private static ReadOnlyMemory<byte> GetAddressKeyTokenPassphrase(
        PgpArmoredMessage token,
        PgpArmoredSignature signature,
        IReadOnlyList<PgpPrivateKey> userKeys)
    {
        var userKeyRing = new PgpPrivateKeyRing(userKeys);
        using var decryptingStream = PgpDecryptingStream.Open(token.Decode().AsStream(), userKeyRing, signature.Decode(), userKeyRing);

        using var passphraseStream = new MemoryStream();
        decryptingStream.CopyTo(passphraseStream);

        if (decryptingStream.GetVerificationResult().Status is not PgpVerificationStatus.Ok)
        {
            throw new ProtonAccountException("Invalid account address key passphrase signature");
        }

        // TODO: avoid another allocation
        return passphraseStream.ToArray();
    }
}
