using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Inventory.Commands;

// Imports through the dispatcher, so adding the item is a nested dispatch with
// its own validation and telemetry.
internal sealed class ImportItemHandler(ICommandDispatcher dispatcher) : CommandHandlerBase<ImportItem, ItemReference>
{
    public override Task ValidateAsync(ImportItem command, IValidationContext context, CancellationToken cancellationToken)
    {
        context.NotEmpty(command.Name);
        return Task.CompletedTask;
    }

    public override async Task<OperationResult<ItemReference>> HandleAsync(ImportItem command, CancellationToken cancellationToken)
    {
        OperationResult<Guid> added = await dispatcher.SendAsync(new AddItem(command.Name, 1), cancellationToken);
        if (added.IsFailure)
        {
            throw added;
        }

        return Created(new ItemReference(added.Value, command.Name));
    }
}
