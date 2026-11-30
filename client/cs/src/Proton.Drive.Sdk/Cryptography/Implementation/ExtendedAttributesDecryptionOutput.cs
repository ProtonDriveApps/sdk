using Proton.Drive.Sdk.Nodes;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// What decrypting extended attributes gives: the decrypted bytes, none if there are none, or why they could not be decrypted, and the verification of who wrote
/// them.
/// </summary>
internal readonly struct ExtendedAttributesDecryptionOutput
{
    public required Result<ReadOnlyMemory<byte>?, DecryptionError> ExtendedAttributes { get; init; }
    public required Result<Author, SignatureVerificationError> Author { get; init; }
}
