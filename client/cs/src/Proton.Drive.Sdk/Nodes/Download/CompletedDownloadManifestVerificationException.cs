namespace Proton.Drive.Sdk.Nodes.Download;

public sealed class CompletedDownloadManifestVerificationException : Exception
{
    public CompletedDownloadManifestVerificationException(string message)
        : base(message)
    {
    }

    public CompletedDownloadManifestVerificationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public CompletedDownloadManifestVerificationException()
    {
    }

    internal CompletedDownloadManifestVerificationException(SignatureVerificationFailureReason reason)
        : base("Cannot verify who uploaded this file")
    {
        Reason = reason;
    }

    /// <summary>
    /// Why the manifest could not be verified. It is null for an exception that was not built by the SDK from a verification.
    /// </summary>
    public SignatureVerificationFailureReason? Reason { get; }
}
