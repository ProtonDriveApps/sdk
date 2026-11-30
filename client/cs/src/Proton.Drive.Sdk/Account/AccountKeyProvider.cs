using Proton.Drive.Sdk.Account.Addresses;
using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Account;

/// <summary>
/// Obtains the keys that the cryptography needs from the account client, one member per use, and returns them as opaque key values. It
/// does no cryptography: it only fetches and builds key values. It is the only caller of the key methods of the account client, which is
/// why the banned symbols analyzer exempts this file. The keys belong to the account client and are never disposed.
/// </summary>
internal sealed class AccountKeyProvider(IProtonAccountClient accountClient)
{
    /// <summary>
    /// Gets the keys of a share creator that has no address: a named creator with no keys, whose address is the empty one, and never an
    /// anonymous author. It makes no call to the account client.
    /// </summary>
    public static AuthorKeys GetKeysOfCreatorWithoutAddress()
    {
        return new AuthorKeys(new Author { EmailAddress = string.Empty }, []);
    }

    /// <summary>
    /// Gets the key that signs for an address. A failure, or a cancellation, propagates.
    /// </summary>
    public async ValueTask<AddressSigningKey> GetAddressSigningKeyAsync(AddressId addressId, CancellationToken cancellationToken)
    {
        var key = await accountClient.GetAddressPrimaryPrivateKeyAsync(addressId, cancellationToken).ConfigureAwait(false);

        return new AddressSigningKey(key);
    }

    /// <summary>
    /// Gets the keys that decrypt for an address. A failure, or a cancellation, propagates.
    /// </summary>
    public async ValueTask<AddressDecryptionKeys> GetAddressDecryptionKeysAsync(AddressId addressId, CancellationToken cancellationToken)
    {
        var keys = await accountClient.GetAddressPrivateKeysAsync(addressId, cancellationToken).ConfigureAwait(false);

        return new AddressDecryptionKeys(keys);
    }

    /// <summary>
    /// Gets the keys of the author of a node, a name, some content or a membership invitation. An empty address is an anonymous author,
    /// for which nothing is requested. Every failure is captured in the result, except when the operation's own cancellation was
    /// requested, which propagates: a cancellation raised by the account client while the token is not cancelled, such as a timeout, is a
    /// failed fetch.
    /// </summary>
    public async ValueTask<AuthorKeys> GetAuthorKeysAsync(string? emailAddress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(emailAddress))
        {
            return new AuthorKeys(Author.Anonymous, []);
        }

        try
        {
            var keys = await accountClient.GetAddressPublicKeysAsync(emailAddress, cancellationToken).ConfigureAwait(false);

            return new AuthorKeys(new Author { EmailAddress = emailAddress }, keys);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            return new AuthorKeys(new Author { EmailAddress = emailAddress }, [], e.ToProtonDriveError());
        }
    }

    /// <summary>
    /// Gets the verification keys of decrypting a folder, or an album: those of the inviter, only when the folder is shared with the user,
    /// of the author of the node, and of the author of the name. The keys of each author are fetched as <see cref="GetAuthorKeysAsync"/>
    /// does, so that no request is made for an empty address, and every failure except the operation's own cancellation is captured. The author of the name reuses the keys of the
    /// author of the node when their addresses are the same.
    /// </summary>
    /// <param name="nodeAuthorEmailAddress">The address that signed the node.</param>
    /// <param name="nameAuthorEmailAddress">The address that signed the name.</param>
    /// <param name="hasMembership">Whether the folder is shared with the user, which makes the keys of the inviter verification keys.</param>
    /// <param name="inviterEmailAddress">The address of the inviter, which only counts with a membership.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async ValueTask<FolderVerificationKeys> GetFolderVerificationKeysAsync(
        string? nodeAuthorEmailAddress,
        string? nameAuthorEmailAddress,
        bool hasMembership,
        string? inviterEmailAddress,
        CancellationToken cancellationToken)
    {
        var inviter = hasMembership
            ? await GetAuthorKeysAsync(inviterEmailAddress, cancellationToken).ConfigureAwait(false)
            : (AuthorKeys?)null;

        var nodeAuthor = await GetAuthorKeysAsync(nodeAuthorEmailAddress, cancellationToken).ConfigureAwait(false);

        var nameAuthor = nameAuthorEmailAddress != nodeAuthorEmailAddress
            ? await GetAuthorKeysAsync(nameAuthorEmailAddress, cancellationToken).ConfigureAwait(false)
            : nodeAuthor;

        return new FolderVerificationKeys(inviter, nodeAuthor, nameAuthor);
    }

    /// <summary>
    /// Gets the verification keys of decrypting a file: those of the inviter, only when the file is shared with the user, of the author of
    /// the content, of the author of the node, and of the author of the name. The keys of each author are fetched as
    /// <see cref="GetAuthorKeysAsync"/> does, so that no request is made for an empty address, and every failure except the operation's own cancellation is captured. The author of
    /// the name reuses the keys of the author of the node when their addresses are the same.
    /// </summary>
    /// <param name="contentAuthorEmailAddress">The address that signed the content.</param>
    /// <param name="nodeAuthorEmailAddress">The address that signed the node.</param>
    /// <param name="nameAuthorEmailAddress">The address that signed the name.</param>
    /// <param name="hasMembership">Whether the file is shared with the user, which makes the keys of the inviter verification keys.</param>
    /// <param name="inviterEmailAddress">The address of the inviter, which only counts with a membership.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async ValueTask<FileVerificationKeys> GetFileVerificationKeysAsync(
        string? contentAuthorEmailAddress,
        string? nodeAuthorEmailAddress,
        string? nameAuthorEmailAddress,
        bool hasMembership,
        string? inviterEmailAddress,
        CancellationToken cancellationToken)
    {
        var inviter = hasMembership
            ? await GetAuthorKeysAsync(inviterEmailAddress, cancellationToken).ConfigureAwait(false)
            : (AuthorKeys?)null;

        var contentAuthor = await GetAuthorKeysAsync(contentAuthorEmailAddress, cancellationToken).ConfigureAwait(false);

        var nodeAuthor = await GetAuthorKeysAsync(nodeAuthorEmailAddress, cancellationToken).ConfigureAwait(false);

        var nameAuthor = nameAuthorEmailAddress != nodeAuthorEmailAddress
            ? await GetAuthorKeysAsync(nameAuthorEmailAddress, cancellationToken).ConfigureAwait(false)
            : nodeAuthor;

        return new FileVerificationKeys(inviter, contentAuthor, nodeAuthor, nameAuthor);
    }
}
