using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of moving one node to another folder, prepared before the API request that moves it: the name, encrypted for the
/// target folder, the passphrase session key wrapped for it, and the hashes of the target name and of the current name.
/// </summary>
internal readonly struct NodeMovePayload
{
    public required PgpArmoredMessage Name { get; init; }

    public required PgpArmoredMessage Passphrase { get; init; }

    public required ReadOnlyMemory<byte> TargetNameHashDigest { get; init; }

    public required ReadOnlyMemory<byte> CurrentNameHashDigest { get; init; }

    /// <summary>
    /// The signature of the passphrase, which only a node that was signed anonymously has.
    /// </summary>
    public PgpArmoredSignature? PassphraseSignature { get; init; }

    /// <summary>
    /// Tells whether the node was signed anonymously, in which case it moves in a batch with other nodes that were, and the request that
    /// carries the batch names the signature address.
    /// </summary>
    public required bool NodeIsSignedAnonymously { get; init; }
}
