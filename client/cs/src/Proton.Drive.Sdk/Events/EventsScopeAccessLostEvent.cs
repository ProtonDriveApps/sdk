namespace Proton.Drive.Sdk.Events;

/// <summary>
/// Represents an event indicating that access to the event scope was lost. This implies loss of access to all trees under that scope.
/// Consumers should stop enumerating events for that scope, stop requesting files or folders in trees of that scope, and usually remove all local data for it.
/// </summary>
/// <remarks>
/// The ID is the cursor from which enumeration was attempted, so it may equal the ID of an event that was already applied./// </remarks>
/// <param name="id">The ID of the event cursor from which events could no longer be enumerated.</param>
public sealed class EventsScopeAccessLostEvent(DriveEventId id) : DriveEvent(id);
