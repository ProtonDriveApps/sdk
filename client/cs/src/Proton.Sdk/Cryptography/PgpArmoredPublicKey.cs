using Proton.Cryptography.Pgp;

namespace Proton.Sdk.Cryptography;

/// <summary>
/// An armored PGP public key, as the text that the API carries.
/// </summary>
/// <param name="armoredText">The ASCII armored text, which is not decoded or checked when it is held.</param>
public readonly struct PgpArmoredPublicKey(ReadOnlyMemory<byte> armoredText) : IPgpArmoredBlock<PgpArmoredPublicKey>
{
    public ReadOnlyMemory<byte> ArmoredText { get; } = armoredText;

    static PgpArmoredPublicKey IPgpArmoredBlock<PgpArmoredPublicKey>.Create(ReadOnlyMemory<byte> armoredText)
    {
        return new PgpArmoredPublicKey(armoredText);
    }

    /// <summary>
    /// Parses the armored text into a public key, and raises the error of the library when it cannot be parsed.
    /// </summary>
    public PgpPublicKey Decode()
    {
        return PgpPublicKey.Import(ArmoredText.Span, PgpEncoding.AsciiArmor);
    }
}
