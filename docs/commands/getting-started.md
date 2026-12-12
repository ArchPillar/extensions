# Getting started with ArchPillar.Extensions.Commands

This walkthrough builds a small command-driven module from scratch — declaring commands, writing handlers with validation, registering everything with DI, and observing the result.

## 1. Install

```xml
<PackageReference Include="ArchPillar.Extensions.Commands" Version="*" />
```

`ArchPillar.Extensions.Pipelines` and `ArchPillar.Extensions.Primitives` are pulled in as dependencies.

## 2. Declare commands

```csharp
using ArchPillar.Extensions.Commands;

public sealed record CreateOrder(string Customer, int Quantity) : ICommand<Guid>;
public sealed record CancelOrder(Guid OrderId)                  : ICommand;
```

`ICommand` when there's no payload to return (status only); `ICommand<TResult>` for commands that return one.

## 3. Write handlers

The optional base classes ship status factories (`Ok`, `Created`, `NotFound`, …) and assert helpers (`EnsureFound`, `Ensure`, `EnsureAuthorized`).

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

public sealed class CreateOrderHandler(OrderContext context)
    : CommandHandlerBase<CreateOrder, Guid>
{
    public override Task ValidateAsync(CreateOrder command, IValidationContext validation, CancellationToken cancellationToken)
    {
        // Field name is auto-captured from the argument expression — pass it
        // explicitly only if you want a friendlier label than "command.Customer".
        validation.NotEmpty(command.Customer)
                  .Range(command.Quantity, 1, 100);
        return Task.CompletedTask;
    }

    public override async Task<OperationResult<Guid>> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
    {
        var customer = await context.Customers.FindAsync([command.Customer], cancellationToken);
        EnsureFound(customer, "Customer not found.");

        var order = new Order(customer, command.Quantity);
        context.Orders.Add(order);
        await context.SaveChangesAsync(cancellationToken);
        return Created(order.Id);       // helper returns OperationResult<Guid>
    }
}

// Failure helpers return OperationFailure. Either return them directly
// (the implicit conversion lifts to the typed result) or throw them:
public override async Task<OperationResult<Guid>> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
{
    if (await context.Orders.AnyAsync(o => o.Customer == command.Customer, cancellationToken))
        return Conflict("Order already exists.");                    // OperationFailure → OperationResult<Guid>

    var order = new Order(command.Customer, command.Quantity);
    context.Orders.Add(order);
    await context.SaveChangesAsync(cancellationToken);
    return Created(order.Id);
}

public sealed class CancelOrderHandler(OrderContext context) : CommandHandlerBase<CancelOrder>
{
    public override Task ValidateAsync(CancelOrder command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.Must(command.OrderId != Guid.Empty, "required", "OrderId is required.", nameof(command.OrderId));
        // Validate persisted state alongside shape — runs in the same scope as
        // the handler's write, so any wrapping transaction is in effect.
        return Task.CompletedTask;
    }

    public override async Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
    {
        var order = await context.Orders.FindAsync([command.OrderId], cancellationToken);
        EnsureFound(order, "Order missing.");

        order.Cancel();
        await context.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}
```

A few patterns to notice:

- `Task.CompletedTask` — `ValidateAsync` returns it from a synchronous body. With the implicit conversion on `OperationResult`, `HandleAsync` can do the same:

  ```csharp
  public override Task<OperationResult> HandleAsync(...) => Ok();
  ```

- `EnsureFound(...)` throws an `OperationException(OperationStatus.NotFound, ...)`. Built-in dispatch validation catches it and writes the carried result back into the dispatch outcome — no need to write the early-return path manually.

- `validation.NotEmpty(...).Range(...)` chains; every helper returns the context so multiple checks accumulate.

## 4. Wire DI

```csharp
using Microsoft.Extensions.DependencyInjection;
using ArchPillar.Extensions.Commands;

services.AddCommands();
services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();
services.AddCommandHandler<CancelOrder, CancelOrderHandler>();
```

`AddCommands()` registers the dispatcher, the shared pipeline, and the two built-in middlewares (telemetry, and dispatch validation, which also turns exceptions into results), which always run first. Validation runs inside the router, so any middleware you add (transactions, unit-of-work, retry, locks) wraps both validation and the handler. A command with no registered handler fails with a 500 whose problem type is `command_handler_missing`, before your middlewares run.

## 5. Dispatch

```csharp
public sealed class OrdersEndpoints(ICommandDispatcher dispatcher)
{
    public async Task<IResult> Create(CreateOrder command)
    {
        OperationResult<Guid> result = await dispatcher.SendAsync(command);
        return result.IsSuccess
            ? Results.Created($"/orders/{result.Value}", null)
            : Results.Json(result.Problem, statusCode: (int)result.Status);
    }

    public async Task<IResult> Cancel(Guid id)
    {
        OperationResult result = await dispatcher.SendAsync(new CancelOrder(id));
        return result.IsSuccess
            ? Results.NoContent()
            : Results.Json(result.Problem, statusCode: (int)result.Status);
    }
}
```

To check a command without running it — a form validating before it submits — call `dispatcher.ValidateAsync(command)`: the same validation, the failure `SendAsync` would return or `Ok`, and no handler runs. See [Validate without handling](features.md#validate-without-handling).

> The snippet above takes a `CreateOrder` directly to keep the walkthrough short. In production code, keep commands internal and map them from a wire-shape request DTO at the API boundary — see [`recommendations.md`](./recommendations.md) for the layered pattern.

## 6. Add a cross-cutting concern

Cross-cutting concerns are middlewares on the shared `Pipeline<CommandContext>` — there's no second mechanism to learn:

```csharp
public sealed class RejectionLoggingMiddleware(ILogger<RejectionLoggingMiddleware> logger)
    : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
    {
        await next(context, cancellationToken);
        if (context.Result is { } result && result.Status.IsClientError())
        {
            logger.LogInformation("{Command} was rejected with {Status}", context.CommandType.Name, result.Status);
        }
    }
}

services.AddPipelineMiddleware<CommandContext, RejectionLoggingMiddleware>();
```

It logs rejections (4xx) only: the built-in telemetry already logs server errors with their exception (step 8).

The middleware you will most likely write next is a database transaction. It has to cope with a handler that dispatches another command, so take the ready-made one in [`recommendations.md`](./recommendations.md#register-a-transaction-middleware-as-your-first-user-middleware): it begins a transaction only when none is active and gives a nested dispatch a savepoint.

## 7. Optional batch handler

When you want bulk inserts to actually be one round-trip, opt into batching. The batch handler is a self-contained unit: it owns both validation and processing for the batch — the per-command `ICommandHandler<CreateOrder>` is not consulted on the batch path.

```csharp
public sealed class CreateOrderBatchHandler(OrderContext context) : IBatchCommandHandler<CreateOrder, Guid>
{
    public Task ValidateAsync(IReadOnlyList<CreateOrder> commands, IValidationContext validation, CancellationToken cancellationToken)
    {
        for (var i = 0; i < commands.Count; i++)
        {
            validation
                .NotEmpty(commands[i].Customer, field: $"commands[{i}].Customer")
                .Range(commands[i].Quantity, 1, 100, field: $"commands[{i}].Quantity");
        }
        return Task.CompletedTask;
    }

    public async Task<OperationResult<IReadOnlyList<Guid>>> HandleBatchAsync(
        IReadOnlyList<CreateOrder> commands, CancellationToken cancellationToken)
    {
        var orders = commands.Select(c => new Order(c.Customer, c.Quantity)).ToArray();
        context.Orders.AddRange(orders);
        await context.SaveChangesAsync(cancellationToken);
        return OperationResult.Ok<IReadOnlyList<Guid>>(orders.Select(o => o.Id).ToArray());
    }
}

services.AddBatchCommandHandler<CreateOrder, Guid, CreateOrderBatchHandler>();
```

`SendBatchAsync` returns a single `OperationResult<IReadOnlyList<Guid>>`. The batch handler's `ValidateAsync` runs on the whole list first; if any error is recorded, the handler is not invoked and the call returns the validation failure. When validation passes, the handler runs and its return value is what the caller sees.

Every batch dispatch runs through the pipeline as a **single dispatch** — wrapping middleware (transactions, retry, telemetry) covers the whole group, so a transaction middleware commits or rolls back the entire batch atomically.

Inside the router, two paths are chosen by what's registered. With a batch handler, the router calls its `ValidateAsync` then `HandleBatchAsync`. Without one, the router runs the per-command `ICommandHandler<CreateOrder>` for each item: it validates every item first, with each item's errors keyed by its index (`[1].command.Customer`), and handles none if any item is invalid; then it handles each item, stopping at the first failure, which carries an `index` extension. Items already handled stay handled unless your wrapping middleware rolls them back. An empty batch returns `NotModified` with an empty list.

## 8. Observe with OpenTelemetry

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(b => b.AddSource(CommandTelemetry.Name))
    .WithMetrics(b => b.AddMeter(CommandTelemetry.Name))
    .UseOtlpExporter();
```

Every dispatch becomes an `Activity` named `Commands.<CommandTypeName>` with a `command.type` tag, and a measurement on the `archpillar.commands.dispatch.duration` histogram, tagged with the command type, status and dispatch kind. It is also logged in the `ArchPillar.Extensions.Commands` category: a Debug line per dispatch with its status and elapsed time, and an Error line, with the exception, for every server error. Telemetry needs logging and metrics registered; every host has both, and a bare `ServiceCollection` calls `AddLogging()` and `AddMetrics()`.

## 9. Validate handlers at startup (optional)

Off by default to keep startup fast. Turn it on when you want a registered handler that can't be constructed (a missing dependency), or a batch handler without its command handler, to surface up front rather than at first dispatch:

```csharp
using var host = builder.Build();
host.Services.ValidateCommandRegistrations();   // throws on the first handler that can't resolve
await host.RunAsync();
```

The extension fails when a batch handler is registered without its command handler, then creates a scope and resolves every registered command handler and batch handler from DI, throwing `InvalidOperationException` with the offending command type's full name on the first failure. If every handler resolves cleanly, the call returns and the host continues to start. It checks only what you registered: a command you never registered still fails at dispatch, with `command_handler_missing`.
