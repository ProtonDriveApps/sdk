using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The secrets that verify the content blocks of a revision draft: the session key that decrypts the beginning of an encrypted block, and the
/// verification code that the token of a verified block is made with. They are neither serialized nor cached.
/// </summary>
/// <param name="sessionKey">The content session key of the revision.</param>
/// <param name="verificationCode">The verification code of the revision.</param>
internal readonly struct BlockVerificationSecrets(PgpSessionKey sessionKey, ReadOnlyMemory<byte> verificationCode)
{
    public PgpSessionKey SessionKey { get; } = sessionKey;

    public ReadOnlyMemory<byte> VerificationCode { get; } = verificationCode;
}
