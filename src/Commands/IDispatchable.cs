namespace ArchPillar.Extensions.Commands;

/// <summary>
/// Marker every command implements, through <see cref="ICommand"/> or
/// <see cref="ICommand{TResult}"/>. Application code implements one of those,
/// never this directly.
/// </summary>
/// <remarks>
/// A middleware sees the command of any dispatch through this type
/// (<see cref="CommandContext.Command"/>, <see cref="CommandContext.BatchCommands"/>),
/// whichever of the two command interfaces it implements.
/// </remarks>
public interface IDispatchable
{
}
