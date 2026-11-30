namespace Proton.Drive.Sdk.Cryptography;

internal sealed class DecryptionError(string message, ProtonDriveError? innerError = null)
    : ProtonDriveError(message, innerError)
{
}
