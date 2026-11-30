using Proton.Drive.Sdk.Account;
using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Shares;

internal static class ShareOperations
{
    public static async ValueTask<ShareAndSecrets> GetShareAsync(ProtonDriveClient client, ShareId shareId, CancellationToken cancellationToken)
    {
        var response = await client.Api.Shares.GetShareAsync(shareId, cancellationToken).ConfigureAwait(false);

        if (response.MembershipAddressId is not { } membershipAddressId)
        {
            throw new InvalidOperationException($"Membership address ID is missing for share \"{shareId}\"");
        }

        var rootFolderId = new NodeUid(response.VolumeId, response.RootLinkId);

        var shareSecrets = await client.Cache.GetOrCreateShareAsync(
            shareId,
            async ct =>
            {
                var decryptedShare = await DecryptShareAsync(
                    client,
                    shareId,
                    response.CreationTime,
                    membershipAddressId,
                    response.Key,
                    response.Passphrase,
                    response.PassphraseSignature,
                    response.CreatorEmailAddress,
                    ct).ConfigureAwait(false);

                return decryptedShare.Secrets;
            },
            cancellationToken).ConfigureAwait(false);

        var share = new Share(shareId, rootFolderId, membershipAddressId, response.Type);

        return new ShareAndSecrets(share, shareSecrets);
    }

    /// <summary>
    /// Decrypts a share with the keys of its membership address and verifies its passphrase against the keys of its creator. The keys of the
    /// creator are fetched to verify the passphrase: a failure to fetch them is a verification failure, and the cancellation
    /// of the operation propagates. A creator without an address is a named creator with no keys, and nothing is fetched. A failed
    /// verification is reported once per share and per client.
    /// </summary>
    public static async ValueTask<DecryptedShare> DecryptShareAsync(
        ProtonDriveClient client,
        ShareId shareId,
        DateTime? creationTime,
        AddressId membershipAddressId,
        PgpArmoredSecretKey key,
        PgpArmoredMessage passphrase,
        PgpArmoredSignature passphraseSignature,
        string? creatorEmailAddress,
        CancellationToken cancellationToken)
    {
        var decryptionKeys = await client.AccountKeyProvider.GetAddressDecryptionKeysAsync(membershipAddressId, cancellationToken).ConfigureAwait(false);

        var creatorKeys = string.IsNullOrEmpty(creatorEmailAddress)
            ? AccountKeyProvider.GetKeysOfCreatorWithoutAddress()
            : await client.AccountKeyProvider.GetAuthorKeysAsync(creatorEmailAddress, cancellationToken).ConfigureAwait(false);

        var decryptedShare = client.Cryptography.Share.DecryptShare(key, passphrase, passphraseSignature, decryptionKeys, creatorKeys);

        client.ShareVerificationReporter.Report(shareId, decryptedShare.KeyAuthor, creationTime);

        return decryptedShare;
    }

    public static async ValueTask<List<Share>> GetSharesAsync(ProtonDriveClient client, ShareType? typeFilter, CancellationToken cancellationToken)
    {
        var response = await client.Api.Shares.GetSharesAsync(typeFilter, cancellationToken).ConfigureAwait(false);

        return response.Shares.Select(dto => new Share(dto.Id, new NodeUid(dto.VolumeId, dto.RootLinkId), default, dto.Type)).ToList();
    }

    public static async ValueTask<ShareAndSecrets> GetContextShareAsync(
        ProtonDriveClient client,
        NodeMetadata nodeMetadata,
        CancellationToken cancellationToken)
    {
        var contextRoot = await TraversalOperations.FindRootForNodeAsync(client, nodeMetadata, cancellationToken).ConfigureAwait(false);
        var contextShareId = contextRoot.MembershipShareId;

        if (!contextShareId.HasValue)
        {
            throw new InvalidOperationException("Node does not have a valid context share");
        }

        return await GetShareAsync(client, (ShareId)contextShareId, cancellationToken).ConfigureAwait(false);
    }
}
