using ArchPillar.Extensions.Commands;

namespace Commands.AotSample.Checks;

// Implements both command shapes on purpose: registering it must fail. The check
// is Commands' one reflection over a command type's interfaces.
internal sealed record AmbiguousCommand : ICommand, ICommand<int>;
