using Proton.Cryptography.Pgp;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

internal readonly record struct PhasedDecryptionOutput<TData>(
    PgpSessionKey SessionKey,
    TData Data,
    AuthorshipVerificationFailure? AuthorshipVerificationFailure = null);
