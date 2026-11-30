using Proton.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The cryptographic part of creating a share with its root folder, prepared before the API request that creates them: what the request
/// carries, and the secrets to keep once they exist. Volumes, photos volumes and devices are all created this way.
/// </summary>
/// <remarks>
/// The root folder is encrypted for the share: its passphrase and name for the share key, and its hash key for its own key.
/// </remarks>
internal readonly struct RootShareCreationPayload
{
    public required PgpArmoredSecretKey ShareKey { get; init; }

    public required PgpArmoredMessage SharePassphrase { get; init; }

    public required PgpArmoredSignature SharePassphraseSignature { get; init; }

    public required PgpArmoredMessage FolderName { get; init; }

    public required PgpArmoredSecretKey FolderKey { get; init; }

    public required PgpArmoredMessage FolderPassphrase { get; init; }

    public required PgpArmoredSignature FolderPassphraseSignature { get; init; }

    public required PgpArmoredMessage FolderHashKey { get; init; }

    public required ShareSecrets ShareSecrets { get; init; }

    public required FolderSecrets RootFolderSecrets { get; init; }
}
