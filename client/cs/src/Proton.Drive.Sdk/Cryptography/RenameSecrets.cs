using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that rename a node: the session key of its name, which a renamed node keeps. They are neither serialized nor cached.
/// </summary>
/// <param name="nameSessionKey">The session key of the name of the node.</param>
internal readonly struct RenameSecrets(PgpSessionKey nameSessionKey)
{
    public PgpSessionKey NameSessionKey { get; } = nameSessionKey;
}
