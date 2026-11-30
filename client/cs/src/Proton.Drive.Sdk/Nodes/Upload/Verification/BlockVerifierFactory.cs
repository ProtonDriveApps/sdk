using Proton.Drive.Sdk.Api.BlockVerification;
using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes.Upload.Verification;

internal sealed class BlockVerifierFactory(HttpClient httpClient, IDriveCryptography cryptography) : IBlockVerifierFactory
{
    private readonly IBlockVerificationApiClient _apiClient = new BlockVerificationApiClient(httpClient);

    public async ValueTask<IBlockVerifier> CreateAsync(
        RevisionUid revisionUid,
        RevisionDraftSecrets draftSecrets,
        CancellationToken cancellationToken)
    {
        var verificationInput = await _apiClient.GetVerificationInputAsync(
            revisionUid.NodeUid.VolumeId,
            revisionUid.NodeUid.LinkId,
            revisionUid.RevisionId,
            cancellationToken).ConfigureAwait(false);

        var verificationSecrets = cryptography.Revision.PrepareBlockVerification(draftSecrets, verificationInput);

        return new BlockVerifier(verificationSecrets, cryptography);
    }
}
