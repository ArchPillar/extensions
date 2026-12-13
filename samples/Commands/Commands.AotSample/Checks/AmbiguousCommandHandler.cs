using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Checks;

internal sealed class AmbiguousCommandHandler : ICommandHandler<AmbiguousCommand>
{
    public Task<OperationResult> HandleAsync(AmbiguousCommand command, CancellationToken cancellationToken)
    {
        return OperationResult.NoContent();
    }
}
