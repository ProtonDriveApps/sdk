using System.Buffers;
using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Nodes.Upload.Verification;

namespace Proton.Drive.Sdk.Nodes.Upload;

/// <summary>
/// Encrypts a content block and has the block verifier verify the encrypted block, encrypting it again when the verification fails, up to a
/// number of retries. It is shared by the upload backends.
/// </summary>
internal static class VerifiedBlockEncryption
{
    /// <summary>
    /// Encrypts a block, then verifies it with the verifier of the draft, which reads the beginning of the encrypted block and of the plaintext.
    /// </summary>
    /// <param name="revisionCrypto">The cryptography of revisions, which encrypts the block.</param>
    /// <param name="secrets">The secrets of the draft.</param>
    /// <param name="plainData">The plaintext of the block, which is read from the start each time that the block is encrypted.</param>
    /// <param name="blockVerifier">The verifier of the blocks of the draft.</param>
    /// <param name="maxRetries">The number of times that a failed verification is retried.</param>
    /// <param name="onVerificationError">Called when a verification failed, with whether a retry helped.</param>
    /// <param name="onRetry">Called before each retry, with the number of the attempt that failed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted block, which the caller disposes, and its verification token.</returns>
    /// <exception cref="SessionKeyAndDataPacketMismatchException">The verification failed after the last retry.</exception>
    public static async ValueTask<(BlockUploadPayload Payload, VerificationToken VerificationToken)> EncryptAndVerifyAsync(
        IRevisionCryptography revisionCrypto,
        RevisionDraftSecrets secrets,
        BlockUploadPlainData plainData,
        IBlockVerifier blockVerifier,
        int maxRetries,
        Func<bool, Task> onVerificationError,
        Action<int>? onRetry,
        CancellationToken cancellationToken)
    {
        var attempt = 0;
        (BlockUploadPayload Payload, VerificationToken VerificationToken)? verifiedBlock = null;

        while (verifiedBlock is null)
        {
            ++attempt;

            verifiedBlock = await EncryptAndVerifyOnceAsync(
                revisionCrypto,
                secrets,
                plainData,
                blockVerifier,
                attempt,
                maxRetries,
                onVerificationError,
                onRetry,
                cancellationToken).ConfigureAwait(false);
        }

        return verifiedBlock.Value;
    }

    /// <summary>
    /// Makes one attempt to encrypt and verify a block. A verification that fails with retries left is not an error: the encrypted block is
    /// disposed of, the retry is reported, and the result is null.
    /// </summary>
    private static async ValueTask<(BlockUploadPayload Payload, VerificationToken VerificationToken)?> EncryptAndVerifyOnceAsync(
        IRevisionCryptography revisionCrypto,
        RevisionDraftSecrets secrets,
        BlockUploadPlainData plainData,
        IBlockVerifier blockVerifier,
        int attempt,
        int maxRetries,
        Func<bool, Task> onVerificationError,
        Action<int>? onRetry,
        CancellationToken cancellationToken)
    {
        plainData.Stream.Seek(0, SeekOrigin.Begin);

        var blockUploadPayload = await revisionCrypto.PrepareBlockUploadAsync(secrets, plainData, cancellationToken).ConfigureAwait(false);

        try
        {
            var minimumDataPacketPrefixLength = (int)Math.Min(DriveCryptography.MinimumBufferBlockSize, blockUploadPayload.EncryptedContentStream.Length);
            var dataPacketPrefixBuffer = ArrayPool<byte>.Shared.Rent(minimumDataPacketPrefixLength);

            try
            {
                blockUploadPayload.EncryptedContentStream.Seek(0, SeekOrigin.Begin);

                var dataPacketPrefixByteCount = await blockUploadPayload.EncryptedContentStream.ReadAtLeastAsync(
                    dataPacketPrefixBuffer,
                    minimumDataPacketPrefixLength,
                    throwOnEndOfStream: true,
                    cancellationToken).ConfigureAwait(false);

                var dataPacketPrefix = dataPacketPrefixBuffer.AsMemory()[..dataPacketPrefixByteCount];

                var plainDataPrefixLength = (int)Math.Min(DriveCryptography.MaxPlainDataVerificationLength, plainData.Stream.Length);
                var verificationToken = blockVerifier.VerifyBlock(dataPacketPrefix, plainData.PrefixForVerification.AsSpan()[..plainDataPrefixLength]);

                // Every earlier attempt failed its verification and was retried, so this attempt is the retry that helped.
                if (attempt > 1)
                {
                    await onVerificationError(true).ConfigureAwait(false);
                }

                return (blockUploadPayload, verificationToken);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(dataPacketPrefixBuffer);
            }
        }
        catch (SessionKeyAndDataPacketMismatchException) when (attempt <= maxRetries)
        {
            await blockUploadPayload.EncryptedContentStream.DisposeAsync().ConfigureAwait(false);
            onRetry?.Invoke(attempt);

            return null;
        }
        catch (SessionKeyAndDataPacketMismatchException)
        {
            await blockUploadPayload.EncryptedContentStream.DisposeAsync().ConfigureAwait(false);
            await onVerificationError(false).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await blockUploadPayload.EncryptedContentStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
