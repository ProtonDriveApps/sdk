using Proton.Cryptography.Pgp;

namespace Proton.Sdk.Cryptography;

/// <summary>
/// An armored PGP signature, as the text that the API carries.
/// </summary>
/// <param name="armoredText">The ASCII armored text, which is not decoded or checked when it is held.</param>
public readonly struct PgpArmoredSignature(ReadOnlyMemory<byte> armoredText) : IPgpArmoredBlock<PgpArmoredSignature>
{
    public ReadOnlyMemory<byte> ArmoredText { get; } = armoredText;

    /// <summary>
    /// Armors the bytes of a signature.
    /// </summary>
    public static PgpArmoredSignature Encode(ReadOnlySpan<byte> signature)
    {
        return new PgpArmoredSignature(PgpArmorEncoder.Encode(signature, PgpBlockType.Signature));
    }

    static PgpArmoredSignature IPgpArmoredBlock<PgpArmoredSignature>.Create(ReadOnlyMemory<byte> armoredText)
    {
        return new PgpArmoredSignature(armoredText);
    }

    /// <summary>
    /// Decodes the armored text into the bytes of the signature, and raises the error of the library when it cannot be decoded.
    /// </summary>
    public ReadOnlyMemory<byte> Decode()
    {
        return PgpArmorDecoder.Decode(ArmoredText.Span);
    }
}
