using Proton.Cryptography.Pgp;
using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal static class RootShareCreation
{
    /// <summary>
    /// Prepares a share and its root folder, signed with the primary key of an address, and the secrets of both. Volumes, photos volumes and
    /// devices are all a share with its root folder: they differ in the API request that carries the result.
    /// </summary>
    public static RootShareCreationPayload Prepare(AddressSigningKey signingKey, ReadOnlyMemory<byte> rootFolderName)
    {
        var addressKey = signingKey.Key;

        var shareKey = KeyGeneration.GeneratePrivateKey();

        var rootFolderKey = KeyGeneration.GeneratePrivateKey();
        var rootFolderPassphraseSessionKey = KeyGeneration.GenerateSessionKey();
        var rootFolderNameSessionKey = KeyGeneration.GenerateSessionKey();
        var rootFolderHashKey = KeyGeneration.GenerateFolderHashKey();

        Span<byte> sharePassphraseBuffer = stackalloc byte[KeyGeneration.PassphraseBufferRequiredLength];
        var sharePassphrase = KeyGeneration.GeneratePassphrase(sharePassphraseBuffer);
        var lockedShareKey = shareKey.Lock(sharePassphrase);

        var encryptedSharePassphrase = addressKey.EncryptAndSign(
            sharePassphrase,
            addressKey,
            out var sharePassphraseSignature,
            PgpEncoding.None,
            PgpCompression.None,
            EncryptionState.Plain,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        Span<byte> folderPassphraseBuffer = stackalloc byte[KeyGeneration.PassphraseBufferRequiredLength];
        var folderPassphrase = KeyGeneration.GeneratePassphrase(folderPassphraseBuffer);

        var lockedFolderKey = rootFolderKey.Lock(folderPassphrase);

        var folderPassphraseEncryptionSecrets = new EncryptionSecrets(shareKey, rootFolderPassphraseSessionKey);
        var encryptedFolderPassphrase = PgpEncrypter.EncryptAndSign(
            folderPassphrase,
            folderPassphraseEncryptionSecrets,
            addressKey,
            out var folderPassphraseSignature,
            PgpEncoding.None,
            PgpCompression.None,
            EncryptionState.Plain,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        var encryptedName = NameEncryption.Encrypt(rootFolderName.Span, shareKey, rootFolderNameSessionKey, addressKey);

        var encryptedHashKey = rootFolderKey.EncryptAndSign(
            rootFolderHashKey,
            rootFolderKey,
            PgpEncoding.None,
            PgpCompression.None,
            PgpProfile.Proton,
            DriveCryptography.AeadStreamingChunkLength);

        var rootFolderSecrets = new NodeSecrets(
            rootFolderKey,
            rootFolderPassphraseSessionKey,
            rootFolderNameSessionKey,
            passphraseForAnonymousMove: null);

        return new RootShareCreationPayload
        {
            ShareKey = PgpArmoredSecretKey.Encode(lockedShareKey),
            SharePassphrase = PgpArmoredMessage.Encode(encryptedSharePassphrase),
            SharePassphraseSignature = PgpArmoredSignature.Encode(sharePassphraseSignature),
            FolderName = PgpArmoredMessage.Encode(encryptedName),
            FolderKey = PgpArmoredSecretKey.Encode(lockedFolderKey),
            FolderPassphrase = PgpArmoredMessage.Encode(encryptedFolderPassphrase),
            FolderPassphraseSignature = PgpArmoredSignature.Encode(folderPassphraseSignature),
            FolderHashKey = PgpArmoredMessage.Encode(encryptedHashKey),
            ShareSecrets = new ShareSecrets(shareKey),
            RootFolderSecrets = new FolderSecrets(rootFolderSecrets, rootFolderHashKey),
        };
    }
}
