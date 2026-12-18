namespace Proton.Drive.Sdk.Nodes;

/// <summary>
/// Owner of the node (who owns the volume where the node is located).
/// </summary>
/// <param name="EmailAddress">Email address of the owner for regular and photo volumes, null otherwise.</param>
/// <param name="OrganizationName">Organization name for org. volumes, null otherwise.</param>
public sealed record OwnedBy(string? EmailAddress = null, string? OrganizationName = null);
