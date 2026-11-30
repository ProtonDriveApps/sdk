using Proton.Drive.Sdk.Api.Shares;
using Proton.Drive.Sdk.Cryptography;

namespace Proton.Drive.Sdk.Nodes;

internal readonly record struct FolderMetadata(
    FolderNode Node,
    FolderSecrets Secrets,
    ShareId? MembershipShareId,
    ReadOnlyMemory<byte> NameHashDigest);
