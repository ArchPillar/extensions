// SKILL-GENERATED (archpillar-commands). Scenario: create and cancel orders as commands, with validation failures and not-found results.
// Regenerate by giving a fresh agent tools/skill-oracle/commands/scenarios.md and the skill, in an
// isolated folder outside the repository.

using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Oracle.Fakes;

namespace Oracle.Orders;

public sealed record CreateOrder(string CustomerId, int Quantity) : ICommand<Guid>;

public sealed record CancelOrder(Guid OrderId) : ICommand;

public sealed class CreateOrderHandler(IOrderStore store) : CommandHandlerBase<CreateOrder, Guid>
{
    public override Task ValidateAsync(CreateOrder command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.NotBlank(command.CustomerId)
                  .Range(command.Quantity, 1, 100);
        return Task.CompletedTask;
    }

    public override Task<OperationResult<Guid>> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
    {
        Guid orderId = store.Create(command.CustomerId, command.Quantity);
        return Created(orderId);
    }
}

public sealed class CancelOrderHandler(IOrderStore store) : CommandHandlerBase<CancelOrder>
{
    private const string OrderNotFound = "Order not found.";

    public override Task ValidateAsync(CancelOrder command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.Require(store.Exists(command.OrderId), OperationStatus.NotFound, "not_found", OrderNotFound);
        return Task.CompletedTask;
    }

    public override Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
    {
        if (!store.Cancel(command.OrderId))
        {
            return NotFound(OrderNotFound);
        }

        return NoContent();
    }
}

public static class OrdersModule
{
    public static IServiceCollection AddOrders(IServiceCollection services)
    {
        services.AddCommands();
        services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();
        services.AddCommandHandler<CancelOrder, CancelOrderHandler>();
        return services;
    }
}
