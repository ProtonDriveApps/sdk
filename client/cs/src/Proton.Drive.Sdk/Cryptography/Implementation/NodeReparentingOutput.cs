using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal readonly struct NodeReparentingOutput
{
    public required PgpArmoredMessage Name { get; init; }
    public required PgpArmoredMessage Passphrase { get; init; }
    public required PgpArmoredSignature? PassphraseSignature { get; init; }
}
