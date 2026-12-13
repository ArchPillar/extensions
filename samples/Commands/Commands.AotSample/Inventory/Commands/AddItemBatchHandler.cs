using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Inventory.Commands;

// Adds a whole batch in one call. It answers Ok, where item by item the batch
// would carry each handler's Created, so a check can tell which path ran.
internal sealed class AddItemBatchHandler(InMemoryItemStore store) : IBatchCommandHandler<AddItem, Guid>
{
    public Task ValidateAsync(IReadOnlyList<AddItem> commands, IValidationContext validation, CancellationToken cancellationToken)
    {
        for (var i = 0; i < commands.Count; i++)
        {
            validation
                .NotEmpty(commands[i].Name, field: $"commands[{i}].Name")
                .Range(commands[i].Quantity, 1, 100, field: $"commands[{i}].Quantity");
        }

        return Task.CompletedTask;
    }

    public Task<OperationResult<IReadOnlyList<Guid>>> HandleBatchAsync(IReadOnlyList<AddItem> commands, CancellationToken cancellationToken)
    {
        Guid[] ids = [.. commands.Select(command => store.Create(command.Name, command.Quantity))];
        return Task.FromResult(OperationResult.Ok<IReadOnlyList<Guid>>(ids));
    }
}
