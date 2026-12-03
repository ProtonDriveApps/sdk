namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// Protects data under a label, and gives it back only for the same label.
/// </summary>
internal interface ISecretsProtector
{
    /// <summary>
    /// The version token of the protected form. It changes when the protected form changes in a way that earlier versions cannot read.
    /// </summary>
    string FormatVersion { get; }

    ReadOnlyMemory<byte> Protect(ReadOnlySpan<char> label, ReadOnlyMemory<byte> data);

    /// <summary>
    /// Gives back the data that a value was protected from.
    /// </summary>
    /// <returns>False if the value cannot be unprotected under this label, without throwing.</returns>
    bool TryUnprotect(ReadOnlySpan<char> label, ReadOnlyMemory<byte> protectedData, out ReadOnlyMemory<byte> data);
}
