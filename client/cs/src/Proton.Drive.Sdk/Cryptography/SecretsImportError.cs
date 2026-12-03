namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// Why stored secrets could not be read back.
/// </summary>
internal enum SecretsImportError
{
    /// <summary>
    /// The bytes were decrypted, but their content cannot be read.
    /// </summary>
    UnreadableContent,

    /// <summary>
    /// The bytes cannot be decrypted: with the key if there is one, for the entry key they were read under.
    /// </summary>
    DecryptionFailed,
}
