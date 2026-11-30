using System.Security.Cryptography;
using Proton.Cryptography.Pgp;
using Proton.Drive.Sdk.Cryptography.Implementation;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The implementation of <see cref="IDriveCryptography"/>.
/// </summary>
internal sealed class DriveCryptography : IDriveCryptography
{
    // This parameter will set the streaming block size for AEAD encryption. Increasing this
    // reduces the number of tags and slightly improves performance, at the cost of more memory
    // consumption during decryption, and encryption due to the verifier which must decrypt the
    // first chunk of the encrypted payload.
    public const int AeadStreamingChunkLength = 1 << 17;

    /// <summary>
    /// The length of the plaintext of a block that the verification of its encryption compares.
    /// </summary>
    public const int MaxPlainDataVerificationLength = 16;

    /// <summary>
    /// The smallest buffer that holds the first chunk of an encrypted payload, which is what decrypting the beginning of it requires.
    /// </summary>
    public static int MinimumBufferBlockSize { get; } = PgpConfiguration.GetAeadDecryptionMinimumInputLength(AeadStreamingChunkLength);

    public IShareCryptography Share { get; } = new ShareCryptography();

    public IVolumeCryptography Volume { get; } = new VolumeCryptography();

    public IDeviceCryptography Device { get; } = new DeviceCryptography();

    public INodeCryptography Node { get; } = new NodeCryptography();

    public IPhotoCryptography Photo { get; } = new PhotoCryptography();

    public IRevisionCryptography Revision { get; } = new RevisionCryptography();

    /// <summary>
    /// Tells whether an exception comes from the cryptography itself, such as a failed decryption, as opposed to the network or the
    /// caller. The PGP library's exception derives from the platform's cryptographic exception.
    /// </summary>
    public static bool IsCryptographicFailure(Exception exception)
    {
        return exception is CryptographicException;
    }
}
