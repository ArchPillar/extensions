using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;

namespace Oracle.Fakes;

// Commands the runner dispatches through a candidate's middleware: one succeeds,
// one fails as a business outcome.
public sealed record SucceedingProbe : ICommand;

public sealed record FailingProbe : ICommand;

public sealed class SucceedingProbeHandler : ICommandHandler<SucceedingProbe>
{
    public Task<OperationResult> HandleAsync(SucceedingProbe command, CancellationToken cancellationToken)
    {
        return OperationResult.NoContent();
    }
}

public sealed class FailingProbeHandler : ICommandHandler<FailingProbe>
{
    public Task<OperationResult> HandleAsync(FailingProbe command, CancellationToken cancellationToken)
    {
        return OperationResult.Conflict("The probe is conflicted.");
    }
}
