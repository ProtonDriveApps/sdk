namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The verification keys of decrypting a folder, or an album: the keys of the inviter, when the folder is shared with the user, and the keys
/// of the authors of the node and the name. The keys are obtained from the account client, which owns them: whoever holds them does not
/// dispose of them. They are neither serialized nor cached.
/// </summary>
/// <param name="inviter">The keys of the inviter, which verify the membership, when the folder is shared with the user.</param>
/// <param name="nodeAuthor">The keys of the author of the node.</param>
/// <param name="nameAuthor">The keys of the author of the name.</param>
internal readonly struct FolderVerificationKeys(AuthorKeys? inviter, AuthorKeys nodeAuthor, AuthorKeys nameAuthor)
{
    public AuthorKeys? Inviter { get; } = inviter;

    public AuthorKeys NodeAuthor { get; } = nodeAuthor;

    public AuthorKeys NameAuthor { get; } = nameAuthor;
}
