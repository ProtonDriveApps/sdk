using Proton.Drive.Sdk.Nodes;

namespace Proton.Drive.Sdk;

/// <summary>
/// An author that could not be verified: who the data claims as its author, and why that claim could not be verified.
/// </summary>
public readonly record struct UnverifiedAuthor(Author ClaimedAuthor, SignatureVerificationException Exception);
