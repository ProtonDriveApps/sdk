namespace Proton.Sdk.Cryptography;

public interface IPgpArmoredBlock<out T>
    where T : IPgpArmoredBlock<T>
{
    ReadOnlyMemory<byte> ArmoredText { get; }

    static abstract T Create(ReadOnlyMemory<byte> armoredText);
}
