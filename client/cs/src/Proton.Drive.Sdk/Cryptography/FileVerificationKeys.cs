namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The verification keys of decrypting a file: the keys of the inviter, when the file is shared with the user, and the keys of the authors
/// of the content, the node and the name. The keys are obtained from the account client, which owns them: whoever holds them does not
/// dispose of them. They are neither serialized nor cached.
/// </summary>
/// <param name="inviter">The keys of the inviter, which verify the membership, when the file is shared with the user.</param>
/// <param name="contentAuthor">The keys of the author of the content, which verify the extended attributes.</param>
/// <param name="nodeAuthor">The keys of the author of the node.</param>
/// <param name="nameAuthor">The keys of the author of the name.</param>
internal readonly struct FileVerificationKeys(AuthorKeys? inviter, AuthorKeys contentAuthor, AuthorKeys nodeAuthor, AuthorKeys nameAuthor)
{
    public AuthorKeys? Inviter { get; } = inviter;

    public AuthorKeys ContentAuthor { get; } = contentAuthor;

    public AuthorKeys NodeAuthor { get; } = nodeAuthor;

    public AuthorKeys NameAuthor { get; } = nameAuthor;
}
