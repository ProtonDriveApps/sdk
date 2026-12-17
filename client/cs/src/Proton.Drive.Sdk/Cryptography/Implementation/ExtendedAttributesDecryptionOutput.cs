using Proton.Drive.Sdk.Nodes.Download;
using Proton.Sdk;

namespace Proton.Drive.Sdk.Cryptography.Implementation;

/// <summary>
/// What decrypting extended attributes gives: the decrypted bytes, none if there are none, or why they could not be decrypted, and the verification of who wrote
/// them.
/// </summary>
internal readonly struct ExtendedAttributesDecryptionOutput
{
    public required Result<ReadOnlyMemory<byte>?, NodeMetadataDecryptionException> ExtendedAttributes { get; init; }
    public required Result<Author, UnverifiedAuthor> Author { get; init; }
}
