using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace Commands.AotSample.Inventory.Commands;

internal sealed class RemoveItemHandler(InMemoryItemStore store) : CommandHandlerBase<RemoveItem>
{
    public override Task ValidateAsync(RemoveItem command, IValidationContext context, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public override Task<OperationResult> HandleAsync(RemoveItem command, CancellationToken cancellationToken)
    {
        // EnsureFound throws an OperationException; dispatch validation turns it
        // back into the 404 it carries.
        EnsureFound(store.Find(command.Id), $"No stock item {command.Id}.");
        store.Remove(command.Id);
        return NoContent();
    }
}
