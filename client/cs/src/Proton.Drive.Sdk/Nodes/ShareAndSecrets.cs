using Proton.Drive.Sdk.Cryptography;
using Proton.Drive.Sdk.Shares;

namespace Proton.Drive.Sdk.Nodes;

internal readonly record struct ShareAndSecrets(Share Share, ShareSecrets Secrets);
