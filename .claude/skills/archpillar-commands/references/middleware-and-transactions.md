# Middleware and transactions

Part of the `archpillar-commands` skill: the ready-made transaction middleware and the recipes for
the other cross-cutting concerns. Every recipe is an `IPipelineMiddleware<CommandContext>` registered
with `services.AddPipelineMiddleware<CommandContext, TMiddleware>()`, which defaults to `Scoped` —
keep it scoped when it takes a `DbContext`. Your middlewares run after the two built-ins, in
registration order: the first one you register is the outermost.

## The transaction middleware

Register it as your **first** user middleware, so its transaction wraps the validation reads and the
handler's writes. `AppDbContext` stands for your EF Core `DbContext`.

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Pipelines;
using Microsoft.EntityFrameworkCore.Storage;

public sealed class TransactionMiddleware(AppDbContext context) : IPipelineMiddleware<CommandContext>
{
    public Task InvokeAsync(
        CommandContext commandContext,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        // A validate-only dispatch writes nothing: no transaction to commit.
        if (commandContext.IsValidateOnly)
        {
            return next(commandContext, cancellationToken);
        }

        IDbContextTransaction? outer = context.Database.CurrentTransaction;
        if (outer is null)
        {
            return RunInTransactionAsync(commandContext, next, cancellationToken);
        }

        if (outer.SupportsSavepoints)
        {
            return RunInSavepointAsync(outer, commandContext, next, cancellationToken);
        }

        // No savepoints: join the outer transaction, whose dispatch decides.
        return next(commandContext, cancellationToken);
    }

    private async Task RunInTransactionAsync(
        CommandContext commandContext, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await next(commandContext, cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        if (commandContext.Result is { IsSuccess: true })
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }

    private static async Task RunInSavepointAsync(
        IDbContextTransaction transaction,
        CommandContext commandContext,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        // Unique per nesting level, and within SQL Server's 32-character limit.
        var savepoint = "command_" + Guid.NewGuid().ToString("N")[..24];
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        try
        {
            await next(commandContext, cancellationToken);
        }
        catch
        {
            await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
            throw;
        }

        if (commandContext.Result is { IsSuccess: true })
        {
            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
        }
        else
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
        }
    }
}
```

```csharp
builder.Services.AddPipelineMiddleware<CommandContext, TransactionMiddleware>(); // first, before the others
```

Why each branch exists:

- **Commit only on a successful `Result`.** A failed command — a validation failure, a returned
  `NotFound` — comes back as a result, not an exception. "Commit unless it threw" would commit it.
- **The `catch`.** An exception passes through this middleware before the built-in dispatch
  validation turns it into a 500, so it must roll back and rethrow here.
- **The validate-only pass-through.** `ValidateAsync` dispatches write nothing; their validation
  reads run outside a transaction, which is fine for an answer that is a snapshot anyway
  (`SendAsync` validates again).
- **The savepoint.** A handler that sends another command through its injected dispatcher runs the
  pipeline again with a transaction already open. The nested dispatch gets a savepoint, so its
  failure undoes only its own writes and the outer dispatch still decides. Without savepoint
  support the nested dispatch joins the outer transaction.
- **A savepoint rollback does not reset the entities the `DbContext` tracks.** After a nested
  failure the context still holds the nested command's changes: have the outer handler return the
  failure (`nested.WithResult<TOuter>()` converts a failure to the outer result type) or reload.
- A transaction opens even when validation then fails — a deliberate trade against a race between
  the validation read and the write. A command with no handler never reaches this middleware, and
  an empty batch never enters the pipeline.

## Recipes

### Act on success: audit, outbox, idempotency key, events

Run the work after `next`, and only when
`context.Result is { IsSuccess: true } && !context.IsValidateOnly` — without the flag check a
validate-only `Ok` sets it off. Register it **after** the transaction middleware to run inside the
transaction (an outbox row commits with the write), **before** it to run after the commit.

### Target one command type

There is one pipeline for every command, so branch inside the middleware rather than registering a
second pipeline. `context.Command` is the command in a single dispatch and `null` in a batch (the
items are in `context.BatchCommands`, and `context.IsBatch` is `true`). So match a single dispatch,
typed, with `context.Command is CreateOrder order`, and either shape with
`context.CommandType == typeof(CreateOrder)`.

### Retry

Retry on exceptions only (a transient database error), never on a failed result: validation errors
stay on `context.Validation` across `next()` calls, so a second pass would record them twice, and a
validation failure is not transient. Register the retry middleware before the transaction middleware
so each attempt runs in a fresh transaction.

### End a dispatch early

Set `context.Result` and do not call `next`. Any failure is accepted
(`context.Result = OperationResult.Forbidden("Tenant is suspended.")`). A success must be the
command's exact result type — plain `OperationResult` for an `ICommand`, `OperationResult<Guid>` for
an `ICommand<Guid>`, `OperationResult<IReadOnlyList<Guid>>` for its batch — or the setter throws and
the caller gets a 500 `command_result_type_mismatch`. Returning without calling `next` and without
setting `Result` is a 500 `command_result_missing`.

### Log rejections, not failures

The built-in telemetry already logs every 5xx at Error with its exception, and every dispatch at
Debug (raise the `ArchPillar.Extensions.Commands` category to `Debug` to see those lines). Log only
rejections (4xx) yourself, if you want them above Debug:

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.Logging;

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
```

## What not to build

| Don't add | Because |
| --- | --- |
| A validation middleware | Validation runs in the router, inside your middlewares, right before the handler |
| An exception-to-status middleware | Dispatch validation turns an `OperationException` into the failure it carries, any other exception into a 500 |
| A tracing, metrics, or failure-logging middleware, or `AddPipelineTelemetry<CommandContext>()` | The built-in telemetry already records a span, a duration, and log lines for every dispatch |
| `AddPipeline<CommandContext, …>()` | It replaces the command pipeline and drops the built-in middlewares |
