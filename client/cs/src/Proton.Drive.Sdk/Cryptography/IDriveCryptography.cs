namespace Proton.Drive.Sdk.Cryptography;

/// <summary>
/// The boundary between the SDK's business code and its cryptography, which it reaches through the cryptography of each area.
/// </summary>
internal interface IDriveCryptography
{
    IShareCryptography Share { get; }

    IVolumeCryptography Volume { get; }

    IDeviceCryptography Device { get; }

    INodeCryptography Node { get; }

    IPhotoCryptography Photo { get; }

    IRevisionCryptography Revision { get; }
}
