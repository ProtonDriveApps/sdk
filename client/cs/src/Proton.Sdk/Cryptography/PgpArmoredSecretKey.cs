using Proton.Cryptography.Pgp;

namespace Proton.Sdk.Cryptography;

/// <summary>
/// An armored PGP secret key, as the text that the API carries.
/// </summary>
/// <param name="armoredText">The ASCII armored text, which is not decoded or checked when it is held.</param>
public readonly struct PgpArmoredSecretKey(ReadOnlyMemory<byte> armoredText) : IPgpArmoredBlock<PgpArmoredSecretKey>
{
    public ReadOnlyMemory<byte> ArmoredText { get; } = armoredText;

    /// <summary>
    /// Armors a secret key.
    /// </summary>
    public static PgpArmoredSecretKey Encode(PgpSecretKey key)
    {
        using var stream = new MemoryStream();

        key.Export(stream, PgpEncoding.AsciiArmor);

        return new PgpArmoredSecretKey(stream.ToArray());
    }

    static PgpArmoredSecretKey IPgpArmoredBlock<PgpArmoredSecretKey>.Create(ReadOnlyMemory<byte> armoredText)
    {
        return new PgpArmoredSecretKey(armoredText);
    }

    /// <summary>
    /// Parses the armored text into a secret key, and raises the error of the library when it cannot be parsed.
    /// </summary>
    public PgpSecretKey Decode()
    {
        return PgpSecretKey.Import(ArmoredText.Span, PgpEncoding.AsciiArmor);
    }
}
