using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Inventory.Commands;

// Implements the interface directly and keeps its default ValidateAsync, where
// the other handlers derive from CommandHandlerBase. It always fails: the scale
// is broken, so the exception becomes a 500.
internal sealed class CountStockHandler : ICommandHandler<CountStock>
{
    public Task<OperationResult> HandleAsync(CountStock command, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("The stock scale is broken.");
    }
}
