using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes.Upload.Verification;

/// <summary>
/// Verifies the blocks of a revision draft: holds the secrets that the cryptography prepared for the draft, and has the cryptography
/// make the verification itself.
/// </summary>
internal sealed class BlockVerifier(BlockVerificationSecrets secrets, IDriveCryptography cryptography) : IBlockVerifier
{
    public VerificationToken VerifyBlock(ReadOnlyMemory<byte> dataPacketPrefix, ReadOnlySpan<byte> plainDataPrefix)
    {
        return cryptography.Revision.VerifyBlock(secrets, dataPacketPrefix, plainDataPrefix);
    }
}
