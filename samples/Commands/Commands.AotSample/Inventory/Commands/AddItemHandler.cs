using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Inventory.Commands;

internal sealed class AddItemHandler(InMemoryItemStore store) : CommandHandlerBase<AddItem, Guid>
{
    public override Task ValidateAsync(AddItem command, IValidationContext context, CancellationToken cancellationToken)
    {
        context
            .NotEmpty(command.Name)
            .Range(command.Quantity, 1, 100);
        return Task.CompletedTask;
    }

    public override Task<OperationResult<Guid>> HandleAsync(AddItem command, CancellationToken cancellationToken)
    {
        // A real store would pass the token to its I/O; this one checks it before writing.
        cancellationToken.ThrowIfCancellationRequested();
        return Created(store.Create(command.Name, command.Quantity));
    }
}
