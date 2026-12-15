namespace Proton.Drive.Sdk.Nodes.Download;

public sealed class SeekingNotSupportedException : ProtonDriveException
{
    public SeekingNotSupportedException()
        : this("This file cannot be read in parts. Download the whole file instead.")
    {
    }

    public SeekingNotSupportedException(string message)
        : base(message)
    {
    }

    public SeekingNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
