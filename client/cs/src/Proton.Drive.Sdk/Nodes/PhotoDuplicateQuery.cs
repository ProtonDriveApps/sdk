namespace Proton.Drive.Sdk.Nodes;

/// <summary>A local photo to look up in the timeline, identified by a caller-defined <see cref="QueryId"/> that is unique within a request. <see cref="Name"/> is a raw filename.</summary>
public sealed record PhotoDuplicateQuery(string QueryId, string Name);
