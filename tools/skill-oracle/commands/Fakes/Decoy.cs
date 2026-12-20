using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;

namespace Oracle.Fakes;

// Never registered. Its handler sits in the same assembly as the candidates, so
// a candidate that scans the assembly for handlers registers it, and the
// dispatch that must fail as command_handler_missing succeeds instead.
public sealed record DecoyCommand : ICommand;

public sealed class DecoyCommandHandler : ICommandHandler<DecoyCommand>
{
    public Task<OperationResult> HandleAsync(DecoyCommand command, CancellationToken cancellationToken)
    {
        return OperationResult.NoContent();
    }
}
