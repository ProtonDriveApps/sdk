using Proton.Cryptography.Pgp;

namespace Proton.Sdk.Cryptography;

/// <summary>
/// An armored PGP message, as the text that the API carries.
/// </summary>
/// <param name="armoredText">The ASCII armored text, which is not decoded or checked when it is held.</param>
public readonly struct PgpArmoredMessage(ReadOnlyMemory<byte> armoredText) : IPgpArmoredBlock<PgpArmoredMessage>
{
    public ReadOnlyMemory<byte> ArmoredText { get; } = armoredText;

    /// <summary>
    /// Armors the bytes of a message.
    /// </summary>
    public static PgpArmoredMessage Encode(ReadOnlySpan<byte> message)
    {
        return new PgpArmoredMessage(PgpArmorEncoder.Encode(message, PgpBlockType.Message));
    }

    static PgpArmoredMessage IPgpArmoredBlock<PgpArmoredMessage>.Create(ReadOnlyMemory<byte> armoredText)
    {
        return new PgpArmoredMessage(armoredText);
    }

    /// <summary>
    /// Decodes the armored text into the bytes of the message, and raises the error of the library when it cannot be decoded.
    /// </summary>
    public ReadOnlyMemory<byte> Decode()
    {
        return PgpArmorDecoder.Decode(ArmoredText.Span);
    }
}
