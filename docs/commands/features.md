# Features of ArchPillar.Extensions.Commands

Every feature the library ships, ordered from the one you reach for first to the
most advanced. Each entry says what the feature does, when to use it, and shows a
compilable example. For the design contract behind these features, see
[`internals/SPEC.md`](./internals/SPEC.md).

## Command dispatch

The dispatcher is the single public entry point. You declare a write operation as
an `ICommand` (status only) or `ICommand<TResult>` (status plus a payload), then
hand an instance to `ICommandDispatcher.SendAsync`. Every dispatch returns an
`OperationResult` / `OperationResult<TResult>` — there is no fire-and-forget
overload, because every command represents intent to change the world and the
caller always observes whether it succeeded.

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;

public sealed record CreateOrder(string Customer, int Quantity) : ICommand<Guid>;
public sealed record CancelOrder(Guid OrderId)                  : ICommand;

public sealed class OrdersService(ICommandDispatcher dispatcher)
{
    public async Task<Guid?> PlaceAsync(string customer, int quantity, CancellationToken cancellationToken)
    {
        OperationResult<Guid> result = await dispatcher.SendAsync(
            new CreateOrder(customer, quantity), cancellationToken);
        return result.IsSuccess ? result.Value : null;
    }
}
```

`ICommand` is for commands with no payload to return; `ICommand<TResult>` for the
ones that produce a value (a new identifier, a projection of the written entity).
Internally both extend the `IDispatchable` marker, which is plumbing — you
never implement `IDispatchable` directly, but any command can be held as one.

### Dispatching a command known only at runtime

A job runner or a queue consumer holds commands it deserialized without knowing
their types at compile time. `SendAsync(IDispatchable)` dispatches any command by
its runtime type: the same handler, validation and pipeline as a typed call.

```csharp
public sealed class JobRunner(ICommandDispatcher dispatcher)
{
    public async Task<bool> RunAsync(IDispatchable job, CancellationToken cancellationToken)
    {
        OperationResult result = await dispatcher.SendAsync(job, cancellationToken);
        return result.IsSuccess;
    }
}
```

The result is untyped; for a command that produces a value it is still the
handler's `OperationResult<TResult>`. When the type is known at the call,
`SendAsync<TResult>` returns the value typed. A command is looked up by its
exact runtime type, so a record derived from `CreateOrder` is a different
command: without its own handler it fails as
[`command_handler_missing`](#when-the-dispatch-itself-is-broken). Seal your
command types.

> Reads do not belong here. This is a write-only dispatcher: queries, list
> endpoints, and search stay out of the pipeline where they are cheap. See
> [`recommendations.md`](./recommendations.md) for the read/write split.

## Handlers

A command type is bound to exactly one handler. Implement
`ICommandHandler<TCommand>` for a no-result command or
`ICommandHandler<TCommand, TResult>` for a result-bearing one. The handler is
where the write happens; its return value becomes the dispatch outcome.

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

public sealed class CancelOrderHandler(OrderContext context) : ICommandHandler<CancelOrder>
{
    public async Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
    {
        var order = await context.Orders.FindAsync([command.OrderId], cancellationToken);
        if (order is null)
        {
            return OperationResult.NotFound("Order not found.");
        }

        order.Cancel();
        await context.SaveChangesAsync(cancellationToken);
        return OperationResult.NoContent();
    }
}
```

Constructor dependencies are resolved from DI, so a handler injects whatever it
needs — a `DbContext`, a repository, the current-user accessor.

### Base classes

Implementing the interface directly works, but the optional
`CommandHandlerBase<TCommand>` / `CommandHandlerBase<TCommand, TResult>` base
classes remove the boilerplate. They ship status factories
(`Ok`, `Created`, `Accepted`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`,
`BadRequest`, plus `NoContent` and `NotModified` on the no-result base class,
since a command with a result returns its value) and assert helpers (`EnsureFound`,
`Ensure`, `EnsureAuthorized`, `EnsureNoConflict`) in the spirit of ASP.NET Core's
`ControllerBase`. They also leave `ValidateAsync` abstract, so the subclass is
forced to make a deliberate choice about validation rather than silently
inheriting a no-op.

```csharp
public sealed class CreateOrderHandler(OrderContext context)
    : CommandHandlerBase<CreateOrder, Guid>
{
    public override Task ValidateAsync(CreateOrder command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.NotEmpty(command.Customer)
                  .Range(command.Quantity, 1, 100);
        return Task.CompletedTask;
    }

    public override async Task<OperationResult<Guid>> HandleAsync(CreateOrder command, CancellationToken cancellationToken)
    {
        var customer = await context.Customers.FindAsync([command.Customer], cancellationToken);
        EnsureFound(customer, "Customer not found.");        // throws → caught by dispatch validation

        var order = new Order(customer, command.Quantity);
        context.Orders.Add(order);
        await context.SaveChangesAsync(cancellationToken);
        return Created(order.Id);                            // factory returns OperationResult<Guid>
    }
}
```

The failure factories (`NotFound`, `Conflict`, …) return an `OperationFailure`
that converts implicitly to the typed result, so you can `return Conflict(...)`
from a `Task<OperationResult<Guid>>` body. The `Ensure*` helpers instead throw an
`OperationException` carrying the same status — use them when the failure path
would otherwise clutter the happy path.

## Validation

Validation lives on the handler, not in a separate middleware, so a validator can
load entities from storage and check against persisted state ("is this order
still cancellable?"). `ValidateAsync` receives an `IValidationContext` that
accumulates `(field, OperationError)` entries; the router calls it immediately
before `HandleAsync`. When any entry was added, the handler is skipped and the
accumulated errors become an `OperationResult` whose `Problem.Errors` is keyed by
field name (RFC 7807 `application/problem+json` shape).

The `ValidationExtensions` helpers are composable — each returns the context so
checks chain — and each carries its own default `OperationStatus`:

| Helper | Default status | Captures field | Notes |
| --- | --- | --- | --- |
| `NotNull` / `NotEmpty` / `NotBlank` | `BadRequest` | yes | shape checks |
| `Range` / `MaxLength` / `MinLength` / `Matches` | `BadRequest` | yes | shape; populate `Extensions` (`min`/`max`/`actual`/`length`/`pattern`) |
| `Exists<T>` | `NotFound` | no (top-level) | a non-field error; alone, its message is the problem's `Type`/`Detail` |
| `Authenticate` | `Unauthorized` | — (top-level) | |
| `Authorize` | `Forbidden` | — (top-level) | |
| `Conflict` | `Conflict` | — (top-level) | |
| `Must` | `BadRequest` | optional | escape hatch |
| `Require` | caller-supplied | optional | full escape hatch |

```csharp
public override async Task ValidateAsync(UpdateNote command, IValidationContext validation, CancellationToken cancellationToken)
{
    // Shape checks — field name auto-captured from the argument expression.
    validation.NotBlank(command.Title)
              .MaxLength(command.Title, 120)
              .NotBlank(command.Body);

    // State checks — read on the same snapshot the handler will write against.
    var note = await context.Notes.FindAsync([command.Id], cancellationToken);
    validation.Exists(note);
    validation.Conflict(note is null || !note.IsArchived, "Cannot update an archived note.");
}
```

### Automatic field-name capture

The first argument to each shape helper — the value being validated — becomes the
field name automatically. The helpers carry a
`[CallerArgumentExpression]` parameter, so `validation.NotEmpty(command.Customer)`
records the field as `command.Customer` without you typing it. Pass `field:`
explicitly only when you want a friendlier label, or when the expression would not
read well (for example, an index into a list — `field: $"commands[{i}].Customer"`).

```csharp
validation.NotEmpty(command.Customer);                       // field => "command.Customer"
validation.NotEmpty(command.Customer, field: "customer");    // field => "customer"
```

### Status precedence

Different errors can fire in one pass. The failure takes one status, by one rule:
**`401` and `403` win; otherwise the smallest status wins.** The order you record
the errors in does not matter. The problem body follows the errors:

| Errors recorded | Status | Problem |
| --- | --- | --- |
| One error | its status | its type and detail; listed under its field when it has one |
| A `401` or `403` among others | `401` / `403` | the access error alone — the caller learns nothing about the input or the entity |
| Several errors | the smallest | type `validation`, "One or more validation errors occurred.", every error in `errors` by field (`""` for errors without one) |

So a blank title on a note that does not exist is a `400` listing both errors;
the same request from a caller who may not edit the note is a `403` and nothing
else. A validation error's status is a failure status: recording one below `400`
throws `ArgumentException`.

> Validation runs *inside the router*, immediately before the handler. That
> placement is deliberate: any user middleware that wraps the dispatch (a
> transaction, a unit-of-work, a distributed lock) wraps both the validation read
> and the handler write, so they see the same transactional snapshot and there is
> no TOCTOU window between "does this exist?" and "update it."

## Validate without handling

`ValidateAsync` and `ValidateBatchAsync` ask whether a dispatch would be accepted
— a form checking its input before it submits, an API offering a dry run — with
exactly the rules `SendAsync` applies. The dispatch runs through the same
pipeline and stops after validation: the result is the failure `SendAsync` would
return, or `Ok`. No handler handles the command, and the result is a plain
`OperationResult` whatever the command's result type.

```csharp
OperationResult check = await dispatcher.ValidateAsync(new CreateNote(title, body), cancellationToken);
if (check.IsFailure)
{
    // The status and problem SendAsync would return: 400 with field errors, 404, 409…
    return Results.Json(check.Problem, statusCode: (int)check.Status);
}

OperationResult batchCheck = await dispatcher.ValidateBatchAsync(notes, cancellationToken);
```

A batch validates the way `SendBatchAsync` does: through the batch handler's
`ValidateAsync` when one is registered, otherwise every item's, with errors keyed
by index. An empty batch is valid: `Ok`, without a handler lookup.

Your middlewares run too, so authentication, tenant resolution and locks are in
place for the validators, and `context.IsValidateOnly` tells them the dispatch
only validates. **A middleware that acts on a successful dispatch — commits a
transaction, writes an audit record, stores an idempotency key, publishes events —
checks it**, or a validate-only `Ok` sets it off:

```csharp
public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
{
    await next(context, cancellationToken);
    if (context.Result is { IsSuccess: true } && !context.IsValidateOnly)
    {
        await outbox.FlushAsync(cancellationToken);
    }
}
```

A valid result is a snapshot: `SendAsync` validates again, against the state at
that time.

## Cross-cutting middleware

Cross-cutting concerns are middlewares on the shared `Pipeline<CommandContext>`,
the same `IPipelineMiddleware<T>` contract from
[`ArchPillar.Extensions.Pipelines`](../pipelines/) — there is no second mechanism
to learn. A middleware written once applies to every command. Your middlewares
run after the built-in ones, in the order you register them — before or after
`AddCommands()` makes no difference — and wrap the router, and therefore both
validation and the handler.

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.Logging;

public sealed class RejectionLoggingMiddleware(ILogger<RejectionLoggingMiddleware> logger)
    : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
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

It logs only rejections (4xx): the built-in [telemetry](#telemetry) already logs
every server error with its exception.

The same pattern covers logging, authorization, idempotency, retry, and
distributed locks. When a middleware needs to target one command type, branch on
`context.CommandType` or `context.Command is CreateOrder` rather
than registering a separate pipeline. A retry middleware should retry on
exceptions only: `CommandContext.Validation` belongs to the dispatch and keeps
its errors across `next()` calls, and a validation failure is not transient
anyway. A middleware that acts on success checks `context.IsValidateOnly`
([Validate without handling](#validate-without-handling)).

A transaction middleware is the most common one, and should usually be your
*first* user middleware so its transaction wraps validation as well as the
handler. It also has to cope with a handler that dispatches another command:
[`recommendations.md`](./recommendations.md#register-a-transaction-middleware-as-your-first-user-middleware)
has one that begins a transaction only when none is active and gives a nested
dispatch a savepoint.

> Register command middlewares with `AddPipelineMiddleware<CommandContext, TMiddleware>()`.
> Calling the Pipelines `AddPipeline<CommandContext, …>()` after `AddCommands()`
> replaces the command pipeline and drops the built-in middlewares.

## Result transport and exceptions

A handler can either `return` a failure or `throw` it; both produce the same
outcome to the caller. Built-in dispatch validation (registered by
`AddCommands()`) turns a throw into an `OperationResult`:

- An `OperationException` carrying a failure — what `EnsureFound`, `Ensure`,
  `Unwrap()`, and `throw OperationResult.NotFound(...)` raise — yields that
  failure, with the `Problem` body intact. It may come from a result of another
  type (a nested dispatch's `OperationResult<TOther>`); the caller still gets its
  status and problem.
- An `OperationCanceledException` from cancelling the dispatch is re-thrown unchanged so the host can react. One the dispatch did not ask for — an `HttpClient` timeout inside the handler — is a 500 like any other unhandled exception.
- Any other exception, or an `OperationException` carrying a success, becomes
  `OperationResult.Failed(ex)` (status 500, the exception captured,
  `Problem.Detail` set to its message).

```csharp
public override async Task<OperationResult> HandleAsync(ArchiveNote command, CancellationToken cancellationToken)
{
    var note = await context.Notes.FindAsync([command.Id], cancellationToken);
    EnsureFound(note);                                       // throw path — middleware writes the 404

    if (note.IsArchived)
    {
        return Conflict("Already archived.");               // return path — same outcome
    }

    note.IsArchived = true;
    await context.SaveChangesAsync(cancellationToken);
    return NoContent();
}
```

A middleware can end a dispatch early by setting `CommandContext.Result` and not
calling `next`. Any failure is accepted. A success must have the command's result
type — `OperationResult<Guid>` for an `ICommand<Guid>` — because that is what the
caller receives.

### When the dispatch itself is broken

A built-in dispatch validation middleware runs before your middlewares and
checks the dispatch, not the command. A broken dispatch is a 500 with its own
problem type, so it reads differently from a handler failure:

| Problem type | Cause |
| --- | --- |
| `command_handler_missing` | No command handler is registered for the command type. Your middlewares do not run, so no transaction is opened for it. When only a batch handler is registered, the detail says the command handler is still required. |
| `command_result_missing` | A middleware returned without calling `next` and without setting `CommandContext.Result`, or a handler returned `null`; the detail names which. For an item of a batch the failure carries the item's `index`. |
| `command_result_type_mismatch` | A middleware set `CommandContext.Result` to a success of the wrong type. The setter throws at once, so the middlewares wrapping it see an exception rather than a success: a transaction rolls back. |

[Startup validation](#startup-validation) catches a registered handler that
cannot be constructed, or a batch handler without its command handler, before
the first dispatch. A command type that was never registered is invisible to it
and surfaces only at dispatch, as `command_handler_missing`.

## Batch handling

When a write is genuinely bulk — a batch insert that should be one round-trip, or
a call to an external API that takes arrays — opt into batching with
`SendBatchAsync`. A batch is one operation: either the whole batch ran and
produced its results, or it produced a single failure that aborted it. The entire
batch flows through the pipeline as a **single dispatch**, so a transaction
middleware commits or rolls back the whole group atomically and the activity
records `command.batch.size` once. `SendBatchAsync` copies your list before the
dispatch starts, so changing the list afterwards cannot affect it; a `null` item
throws `ArgumentNullException`.

A batch carries one command type: the type its items share at runtime. A list of
`IDispatchable` (queued jobs, say) dispatches like a typed list, with an untyped
result as for [`SendAsync(IDispatchable)`](#dispatching-a-command-known-only-at-runtime).
Items of different types throw `ArgumentException` at the call.

An empty batch changes nothing: it returns `NotModified` (with an empty list for
the result-bearing form) before any handler lookup, so it needs no handler, also
for an empty list of `IDispatchable`. No middleware runs and no span is recorded.
The untyped `SendBatchAsync` answers a plain `NotModified` even for a
result-bearing command, since no handler ran; use `SendBatchAsync<TCommand,
TResult>` when you want the typed empty list.

There are two ways the router processes a batch, chosen by registration.

### With a registered batch handler

Register an `IBatchCommandHandler<TCommand>` (or `…<TCommand, TResult>`) and the
router routes batch dispatches to it. The batch handler is self-contained: it owns
both validation and processing for the whole list, and the per-command
`ICommandHandler<TCommand>` is *not* consulted on this path. Per-item shape checks
typically loop over the list with index-keyed field labels so each failure
surfaces as a field-keyed entry.

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

public sealed class CreateOrderBatchHandler(OrderContext context)
    : IBatchCommandHandler<CreateOrder, Guid>
{
    public Task ValidateAsync(
        IReadOnlyList<CreateOrder> commands, IValidationContext validation, CancellationToken cancellationToken)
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
        await context.SaveChangesAsync(cancellationToken);   // one round-trip for the whole batch
        return OperationResult.Ok<IReadOnlyList<Guid>>(orders.Select(o => o.Id).ToArray());
    }
}

services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();   // single handler required too
services.AddBatchCommandHandler<CreateOrder, Guid, CreateOrderBatchHandler>();
```

Validation is all-or-nothing: if any entry was added, `HandleBatchAsync` is not
invoked and the call returns the validation failure. On success the handler's
return value is what the caller sees.

```csharp
OperationResult<IReadOnlyList<Guid>> result = await dispatcher.SendBatchAsync<CreateOrder, Guid>(
    [new CreateOrder("alice", 2), new CreateOrder("bob", 5)], cancellationToken);
```

### Without a batch handler

If no batch handler is registered, `SendBatchAsync` still works: the router runs
the per-command `ICommandHandler<TCommand>` for each item, in two passes.

1. **Every item is validated first.** Each item's errors come back keyed by its
   index — `[1].command.Customer`, or `[1]` for an error with no field — and each
   item's validator sees only its own errors. Any error stops the batch before an
   item is handled, so an invalid item changes nothing.
2. **Then every item is handled.** Handling stops at the first failure, which
   carries an `index` extension in its `Problem` naming the failed item. Items
   already handled are not rolled back unless your wrapping middleware does it.

On full success the status is the one every item returned (`Created` when every
item created something), or `Ok` when they differ. The result-bearing form
carries every item's value in input order.

```csharp
// No CreateOrderBatchHandler registered — the router fans out per item.
OperationResult<IReadOnlyList<Guid>> result = await dispatcher.SendBatchAsync<CreateOrder, Guid>(
    [new CreateOrder("alice", 2), new CreateOrder("bob", 5)], cancellationToken);
```

> For "small N" cases where you do not need batch atomicity, an explicit loop of
> `SendAsync` calls in your own code is just as clear and skips the batch path
> entirely.

## Telemetry

`AddCommands()` registers the built-in telemetry middleware. It observes every
dispatch under one name, `CommandTelemetry.Name`
(`"ArchPillar.Extensions.Commands"`): a span on the Commands-owned
`ActivitySource`, a duration on the `Meter` of that name, and log lines in that
logger category. It runs first, so it sees every dispatch's final result, and
it never changes it.

Telemetry requires logging and metrics: `AddCommands()` needs an
`ILoggerFactory` and an `IMeterFactory` in the container. Every host registers
both. On a bare `ServiceCollection` (a benchmark, say), call
`services.AddLogging()` and `services.AddMetrics()`; otherwise building the
provider with `ValidateOnBuild` fails, naming the missing one.

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(CommandTelemetry.Name))
    .WithMetrics(metrics => metrics.AddMeter(CommandTelemetry.Name))
    .UseOtlpExporter();
```

### Traces

Because the source is owned by this library, subscribers can opt into command
dispatches without also receiving every other pipeline's activities. Each
activity is named after the command's runtime type, `Commands.<CommandTypeName>`,
and carries a `command.type` tag with its full name (plus `command.batch.size`
for batches, and `command.validate_only` = `true` for a
[validate-only dispatch](#validate-without-handling)); the tag names are
constants on `CommandTelemetry`. When the dispatch fails — dispatch validation
absorbs a throw, the dispatch is [broken](#when-the-dispatch-itself-is-broken),
or the router writes a failure — the activity is marked `Error` with the
failure detail and a `command.status` tag. A failure that carries an exception
also gets an `exception` event with its type, message and stack trace. A
command dispatched from inside a handler gets its own activity, a child of the
outer one.

### Metrics

Every dispatch records its duration, in seconds, on the
`archpillar.commands.dispatch.duration` histogram (`CommandTelemetry.DispatchDuration`).
A batch is one measurement. Each measurement carries:

| Tag | Value |
| --- | --- |
| `command.type` | The full name of the command's runtime type |
| `command.status` | The result's status, as its number (`200`, `404`, …) |
| `error.type` | In place of `command.status` for a cancelled dispatch: the exception's full type name |
| `command.dispatch.kind` | `command`, `batch`, `validation` or `batch validation` |

The histogram's count is the throughput: dispatches per second, by command
type, status and kind. Its bucket boundaries, from 5 ms to 10 s, are the ones
ASP.NET Core advises for `http.server.request.duration`, so dispatch and request
durations line up; override them with an OpenTelemetry view on
`CommandTelemetry.DispatchDuration`. The histogram exports nothing until the
first dispatch. A cancelled dispatch is measured too, so throughput and latency
include it; it has no result, so it carries `error.type`
(`CommandTelemetry.ErrorTypeTag`, OpenTelemetry's name for how an operation
ended in error) instead of a status.

### Logs

The middleware logs through source-generated `[LoggerMessage]` methods, so a
disabled level costs one check and no formatting.

| Event | Level | When | Message |
| --- | --- | --- | --- |
| 1 `DispatchEnded` | Debug | Every dispatch that ends with a result | `Dispatched {CommandType} ({DispatchKind}) in {ElapsedMilliseconds} ms: {Status}` |
| 2 `DispatchFailed` | Error | A 5xx result | `Dispatching {CommandType} failed with {Status}: {Detail}`, with the result's exception |
| 3 `DispatchAborted` | Debug | A cancelled dispatch | `Dispatching {CommandType} ({DispatchKind}) was aborted after {ElapsedMilliseconds} ms by {ErrorType}` |

`DispatchKind` is `command`, `batch`, `validation` or `batch validation`. A
4xx result — a validation failure, a not-found — is a business outcome, so it
gets only the Debug line. A server error is logged here, with the exception
that dispatch validation turned into the result, so the stack trace survives
the conversion to a 500. The stack trace is logged once: when a nested
dispatch's failure becomes the outer dispatch's result, the outer Error line
leaves the exception out (Commands marks a logged exception in its
`Exception.Data`). A cancelled dispatch is not a failure: it gets only the
Debug `DispatchAborted` line, naming the exception's type.

To see the Debug lines for Commands alone, set its category's level:

```json
{
  "Logging": {
    "LogLevel": {
      "ArchPillar.Extensions.Commands": "Debug"
    }
  }
}
```

## Cancellation

A `CancellationToken` flows through every middleware and into the handler.
Cancelling the dispatch is not converted into a result: the
`OperationCanceledException` propagates unchanged through dispatch validation
so the host can observe the cancellation rather than seeing a synthesized failure.
An `OperationCanceledException` the dispatch did not ask for — an `HttpClient`
timeout inside the handler — is a 500, like any unhandled exception. A batch without a batch
handler checks the token before validating and before handling each item, so a
cancelled batch stops before its next item.

```csharp
public async Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
{
    var order = await context.Orders.FindAsync([command.OrderId], cancellationToken);
    EnsureFound(order);
    order.Cancel();
    await context.SaveChangesAsync(cancellationToken);       // throws OperationCanceledException on cancel — propagates
    return NoContent();
}
```

## DI registration

`AddCommands()` registers the dispatcher, the `CommandRouter` terminal handler,
the two built-in middlewares (telemetry, and dispatch validation, which also
turns exceptions into results), and
the shared `Pipeline<CommandContext>`, composed with the built-ins first. Calling
it twice changes nothing. Each handler is then registered explicitly — there is
no assembly scanning, no `MakeGenericMethod`, and no source generator, which
keeps the library AOT/trim-safe. Every `AddCommandHandler<TCommand, THandler>`
closes its generic types at the registration site in a typed registration.

```csharp
using ArchPillar.Extensions.Commands;
using Microsoft.Extensions.DependencyInjection;

services.AddCommands();
services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();
services.AddCommandHandler<CancelOrder, CancelOrderHandler>();
services.AddBatchCommandHandler<CreateOrder, Guid, CreateOrderBatchHandler>();   // optional
```

Handlers default to a `Scoped` lifetime; pass a `ServiceLifetime` to override.
A command type's registration is looked up on first dispatch and then cached, so
host startup stays proportional to commands actually used. Registering a command
type twice is allowed: the last registration wins, as it does for services. A
batch handler is optional, but needs the command handler for the same command
type.

A command type is one command with one handler, so it implements exactly one of
`ICommand` and `ICommand<TResult>`. `AddCommandHandler` throws
`InvalidOperationException` for a type that implements two, naming them; split
it into separate command types.

### Startup validation

By default a registered handler that cannot be constructed surfaces on first
dispatch. To surface it at startup instead, call `ValidateCommandRegistrations()`
on the built provider. It fails when a batch handler is registered without its
command handler, then creates a scope and resolves every registered command
handler and batch handler, throwing `InvalidOperationException` naming the first
command whose handler cannot be constructed. It checks only what you registered:
a command type you never registered still fails at dispatch, with
`command_handler_missing`.

```csharp
WebApplication app = builder.Build();
app.Services.ValidateCommandRegistrations();   // throws on the first handler that cannot resolve
await app.RunAsync();
```

Leave it off for fast development cycles; turn it on once a service has more than a
handful of commands.

## Testing

The `ArchPillar.Extensions.Commands.Testing` add-on runs your handlers and
middlewares the way production does: on a real host, through the real pipeline,
one dispatch per scope. It works with any test framework, and depends on
`Microsoft.Extensions.Hosting`.

```csharp
using ArchPillar.Extensions.Commands.Testing;

using IHost host = CommandTestHost.Create(services =>
{
    services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();
    services.AddPipelineMiddleware<CommandContext, RejectionLoggingMiddleware>();
});

OperationResult<Guid> result = await host.Services.DispatchAsync(
    dispatcher => dispatcher.SendAsync(new CreateOrder("alice", 3)));
```

- `CommandTestHost.Create` calls `AddCommands()`, then your registrations, and
  builds with scope and build validation of the service provider turned on: a
  singleton that captures a scoped service fails when the host is built.
- `DispatchAsync` extends `IServiceProvider`, so it works on a test host's
  `Services` and on `WebApplicationFactory.Services` alike. Each call runs in a
  fresh scope.
- `CommandActivityRecorder` records the command activities that stop while it
  is alive. `For<TCommand>()` returns those of one command type, matched by the
  full type name in the `CommandTelemetry.CommandTypeTag` tag, so tests
  running in parallel, or a same-named command in another class, don't
  interfere.

```csharp
using var recorder = new CommandActivityRecorder();

await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateOrder("", 0)));

Activity activity = Assert.Single(recorder.For<CreateOrder>());
Assert.Equal(ActivityStatusCode.Error, activity.Status);
```
