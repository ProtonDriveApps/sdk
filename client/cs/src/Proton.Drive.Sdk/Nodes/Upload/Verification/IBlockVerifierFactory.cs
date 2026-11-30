using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes.Upload.Verification;

internal interface IBlockVerifierFactory
{
    ValueTask<IBlockVerifier> CreateAsync(RevisionUid revisionUid, RevisionDraftSecrets draftSecrets, CancellationToken cancellationToken);
}
