# Recommendations

Patterns and guidance for using ArchPillar.Extensions.Commands in production
applications, with a focus on ASP.NET Core Minimal APIs.

A complete, runnable companion to this document lives in
[`samples/Commands/Commands.WebApiSample/`](../../samples/Commands/Commands.WebApiSample/) —
a small Notes service with EF Core (SQLite in-memory), a `TransactionMiddleware`,
batching, and telemetry wired up. The patterns below are the same patterns that
sample uses.

## Use the dispatcher for writes only

Commands are the write side. Reads — list, detail, search, paginate — should
stay out of the command pipeline. They don't mutate state, they don't need a
transactional shell, and pushing them through validation + middleware
introduces overhead without buying anything.

```csharp
// GET /notes — straight to EF Core. No dispatcher.
group.MapGet("/", async (NotesDbContext context, CancellationToken cancellationToken) =>
{
    var notes = await context.Notes
        .OrderByDescending(note => note.CreatedAt)
        .Select(note => new NoteResponse(note.Id, note.Title, note.Body, note.IsArchived))
        .ToListAsync(cancellationToken);
    return Results.Ok(notes);
});

// POST /notes — through the dispatcher.
group.MapPost("/", async (CreateNote command, ICommandDispatcher dispatcher, CancellationToken cancellationToken) =>
{
    OperationResult<Guid> result = await dispatcher.SendAsync(command, cancellationToken);
    return result.IsSuccess
        ? Results.Created($"/notes/{result.Value}", new { id = result.Value })
        : result.ToProblemResult();
});
```

The split keeps the dispatcher's job clear: every command that flows through
it represents intent to change the world. Reads stay where they're cheap.

## Keep commands internal; map at the API boundary

Commands are the internal service contract. The HTTP wire shape is a separate
concern: it gets versioned for clients, accumulates serialization quirks, and
needs to evolve without dragging the domain along. Don't bind a command record
straight from the request body — bind a request DTO and map it into the
command inside the endpoint.

```csharp
// API layer — versioned with the wire contract.
public sealed record CreateNoteRequest(string? Title, string? Body);

// Domain layer — versioned with the service.
internal sealed record CreateNote(string Title, string Body) : ICommand<Guid>;

group.MapPost("/", async (
    CreateNoteRequest request,
    ICommandDispatcher dispatcher,
    CancellationToken cancellationToken) =>
{
    var command = new CreateNote(request.Title ?? string.Empty, request.Body ?? string.Empty);
    OperationResult<Guid> result = await dispatcher.SendAsync(command, cancellationToken);
    return result.IsSuccess
        ? Results.Created($"/notes/{result.Value}", new { id = result.Value })
        : result.ToProblemResult();
});
```

Three reasons the seam matters:

1. **Stability.** A REST client serializes against the request DTO. If a
   downstream domain refactor renames a command property or splits one command
   into two, only the mapper inside the endpoint changes.
2. **Reach.** The dispatcher is reachable from non-HTTP callers — background
   workers, scheduled jobs, internal services that hold an
   `ICommandDispatcher`. Tying the command to a wire DTO leaks JSON-shaped
   nullability, validation attributes, and binding annotations into a
   contract those callers shouldn't see.
3. **Identity safety.** When the URL carries identity (`PUT /notes/{id}`,
   `POST /notes/{id}/archive`), composing the command from the route value
   keeps the route authoritative and prevents a client spoofing the ID via
   the body.

```csharp
public sealed record UpdateNoteRequest(string? Title, string? Body);

group.MapPut("/{id:guid}", async (
    Guid id,
    UpdateNoteRequest request,
    ICommandDispatcher dispatcher,
    CancellationToken cancellationToken) =>
{
    var command = new UpdateNote(id, request.Title ?? string.Empty, request.Body ?? string.Empty);
    OperationResult result = await dispatcher.SendAsync(command, cancellationToken);
    return result.IsSuccess ? Results.NoContent() : result.ToProblemResult();
});
```

### Where validation lives

The command's `ValidateAsync` is the authoritative validator — it sees the
same persisted state the handler sees, runs inside the same transaction, and
applies whether the dispatch came from HTTP, a job, or a test. Don't move
domain rules out of it.

API-layer validation is still useful as a *front guard* — a wire-shape check
that short-circuits malformed requests before they cost a dispatch:

- A request DTO with `[Required]` / `[MaxLength]` attributes plus an endpoint
  filter (or a FluentValidation validator on the DTO) gives clients a 400 for
  obviously broken payloads.
- It does not replace the command validator — it complements it. The command
  validator is what runs in non-HTTP paths.

When the two would say the same thing (`NotBlank`, `MaxLength`), pick one
layer and own the rule there. Defer to the command validator unless the
front guard buys something the dispatcher can't.

## Authentication and authorization at the right layer

Two flavors of "auth" show up in a typical service. They live in different
places:

| Concern | Where it lives | How |
| --- | --- | --- |
| Is the request authenticated? Does the principal hold the right role/scope? | API layer | ASP.NET authentication middleware, `RequireAuthorization()`, `[Authorize]` |
| Does *this* user have permission to operate on *this* entity? | Command layer | `validation.Authorize(...)` / `validation.Authenticate(...)` inside `ValidateAsync` |

```csharp
// HTTP-level — protocol concern, settled before the dispatcher is touched.
group.MapPost("/{id:guid}/archive", ArchiveAsync)
     .RequireAuthorization("notes.write");

// Domain-level — runs inside the transaction, sees the entity.
public override async Task ValidateAsync(ArchiveNote command, IValidationContext validation, CancellationToken cancellationToken)
{
    var note = await context.Notes.FindAsync([command.Id], cancellationToken);
    validation.Exists(note);
    validation.Authorize(note is null || note.OwnerId == currentUser.Id, "Only the owner can archive a note.");
}
```

Keeping the split is what lets the same command work from a job runner that
has no HTTP principal: the API gate is gone, but the domain check still
fires because it's part of the command's own contract.

## Project failures to RFC 7807 with one helper

`OperationResult.Problem` is already shaped like `application/problem+json`, so
a one-liner extension is enough to produce a problem response. Keep it
narrow — handle only the failure case so endpoints retain control of the
success shape (`Created`, `NoContent`, `Ok` with a custom DTO).

```csharp
internal static class OperationResultExtensions
{
    public static IResult ToProblemResult(this OperationResult result)
        => Results.Json(result.Problem, statusCode: (int)result.Status);
}
```

If you want richer integration (Swagger schemas, content-negotiation), wire
`OperationProblem` into `ProblemDetails` directly — the field names already
match.

## Register a transaction middleware as your first user middleware

The router runs validation immediately before the handler, so any user-supplied
middleware that wraps the dispatch wraps both halves. A transaction middleware
gives you ACID per command and eliminates the TOCTOU window between the read
the validator does ("does this entity exist?") and the write the handler does
("update it").

```csharp
internal sealed class TransactionMiddleware(NotesDbContext context) : IPipelineMiddleware<CommandContext>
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

services.AddPipelineMiddleware<CommandContext, TransactionMiddleware>();
```

A handler can dispatch another command through the same scoped
`ICommandDispatcher`, and that dispatch runs through the middleware again.
The middleware therefore begins a transaction only when none is active; a
nested dispatch gets a savepoint, so its failure undoes only its own writes,
and the outer dispatch still decides whether everything commits. Where the
provider has no savepoints, the nested dispatch joins the outer transaction.
The `catch` matters: an exception passes through this middleware before the
built-in exception middleware turns it into a result.

A savepoint rollback undoes the database writes, not the entities EF Core
tracks in memory: after a nested failure, the `DbContext` still holds the
nested command's changes. The planned EF Core package resets them and refuses
to dispatch on a `DbContext` with unsaved changes; until then, have the outer
handler stop or reload after a nested failure.

The trade-off: a transaction is opened even when validation fails. In
practice that cost is rounding error compared to the cost of a TOCTOU bug,
and `OperationException` short-circuits cleanly so the rollback path stays
fast. A dispatch that cannot run at all — no handler registered — ends before
your middlewares, so it never opens one, and an empty batch never enters the
pipeline.

The first check lets a [validate-only dispatch](./features.md#validate-without-handling)
through without a transaction: it writes nothing, and its answer is a snapshot
anyway (`SendAsync` validates again). Any middleware of yours that acts on a
successful dispatch — audit, idempotency record, outbox, events — needs the same
check, or a validate-only `Ok` sets it off. A retry middleware re-running a
validate-only dispatch follows the same rule as any other: validation errors
accumulate on the dispatch's context across `next()` calls.

## Validate against persisted state in `ValidateAsync`

The default validator implementations check shape (`NotBlank`, `MaxLength`,
`Range`). The interesting validators check state — and they should live in
`ValidateAsync`, not at the top of `HandleAsync`.

```csharp
public override async Task ValidateAsync(UpdateNote command, IValidationContext validation, CancellationToken cancellationToken)
{
    validation.NotBlank(command.Title)
              .MaxLength(command.Title, 120)
              .NotBlank(command.Body)
              .MaxLength(command.Body, 4_000);

    var note = await context.Notes.FindAsync([command.Id], cancellationToken);
    validation.Exists(note);
    validation.Conflict(note is null || !note.IsArchived, "Cannot update an archived note.");
}
```

Why `ValidateAsync` and not `HandleAsync`? Three reasons:

1. **All errors at once.** The validator accumulates every failure. The
   client gets one response describing every problem, not a stream of
   single-error round-trips.
2. **Status precedence is automatic.** A `forbidden` error wins over a
   `bad_request` even if both fire — the precedence rule handles it without
   code in the handler.
3. **Same transactional snapshot.** Because validation runs inside the
   router (and therefore inside the transaction middleware), the read and
   the write both see the same database snapshot. No race.

## Throw `OperationResult` from handlers when it reads better

Inside a handler, you can either return a failure or throw it. Both produce
the same outcome to the caller; pick whichever keeps the code linear.

```csharp
public override async Task<OperationResult> HandleAsync(ArchiveNote command, CancellationToken cancellationToken)
{
    var note = await context.Notes.FindAsync([command.Id], cancellationToken);
    EnsureFound(note);                                  // throws → dispatch validation catches it

    if (note.IsArchived) return Conflict("Already archived.");   // OperationFailure → result

    note.IsArchived = true;
    await context.SaveChangesAsync(cancellationToken);
    return NoContent();
}
```

`EnsureFound` is shorthand for `throw OperationResult.NotFound(...)`. Use it
when the missing-entity path would clutter the happy path; use
`return Conflict(...)` when the failure path is the same shape as success and
returning is clearer than throwing.

## Use batching for actual bulk operations

`SendBatchAsync<TCommand>` returns a single `OperationResult`;
`SendBatchAsync<TCommand, TResult>` returns
`OperationResult<IReadOnlyList<TResult>>`. The batch is one operation —
either it ran and produced its results, or it produced one failure. Two
cases call for it:

- **Bulk inserts.** A batch handler can do one `SaveChangesAsync` for the
  whole input instead of N round-trips.
- **External APIs that take arrays.** Mirror their shape so you don't pay
  the per-call overhead.

The batch handler is a self-contained unit: it owns both validation and
processing for the batch. The single-command `ICommandHandler<TCommand>` is
*not* consulted on the batch path. Per-item shape checks live inside
`IBatchCommandHandler<TCommand>.ValidateAsync` (typically a loop over the
list using index-keyed validator calls — `commands[i].Title` etc.). The
handler runs only when no validation errors were recorded, so it can
assume every input is acceptable.

Every batch dispatch goes through the pipeline as a single dispatch.
Wrapping middleware (transaction, retry, telemetry) covers the whole
group — so a transaction middleware commits or rolls back the entire
batch atomically, and the activity records the batch size as a tag.

Inside the router, two paths are chosen by what's registered:

- **Batch handler registered** — the router calls the batch handler's
  `ValidateAsync` then `HandleBatchAsync`. The handler decides what
  validation to apply across the whole list (typically a loop with
  index-keyed field arguments — `commands[0].Title` etc.) and produces
  one result for the batch.
- **No batch handler** — the router runs the per-command
  `ICommandHandler<TCommand>` for each item, in two passes. First it
  validates every item: errors come back keyed by the item's index
  (`[2].command.Title`, or `[2]` for an error with no field), and any
  error stops the batch before an item is handled. Then it handles
  every item, stopping at the first failure, which carries an `index`
  extension naming the failed item. Items already handled are not
  rolled back unless your wrapping middleware does it (a transaction
  middleware seeing the failed `OperationResult` will roll the lot
  back). On full success the status is the one every item returned,
  or `Ok` when they differ, and the result-bearing form carries every
  item's value in input order.

An empty batch changes nothing: it returns `NotModified` (with an empty
list for the result-bearing form) without a handler lookup or your
middlewares.

For "small N" cases where you don't need batch atomicity, an explicit
loop calling `SendAsync` in your endpoint is just as clear.

## Validate handler registrations at startup

Off by default to keep development cycles fast. Turn it on once your service
has more than a handful of commands, so a registration that cannot work — a
handler with a missing dependency, or a batch handler without its command
handler — surfaces at startup rather than on the first dispatch:

```csharp
WebApplication app = builder.Build();
app.Services.ValidateCommandRegistrations();   // throws on the first handler that can't resolve
await app.RunAsync();
```

The check fails when a batch handler is registered without the command
handler it requires, then creates a scope and resolves every registered
command handler and batch handler from DI. If they all resolve, the call
returns and the host continues to start.

The check sees only what you registered. A command type with no registration
at all still fails at dispatch, with a 500 whose problem type is
`command_handler_missing`, before any of your middlewares run.

## Subscribe to telemetry from one source

Every dispatch produces an `Activity` on `CommandTelemetry.Name`
(`"ArchPillar.Extensions.Commands"`), a duration measurement on the meter of
the same name, and log lines in the logger category of the same name.

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(CommandTelemetry.Name))
    .WithMetrics(metrics => metrics.AddMeter(CommandTelemetry.Name))
    .UseOtlpExporter();
```

Each activity is named `Commands.<CommandTypeName>` and carries a
`command.type` tag with the full type name. Combine with the equivalent
`PipelineActivitySource` subscription if you also use bare pipelines for
non-command workflows.

Don't add a throughput counter: the duration histogram's count already gives
dispatches per second, by command type, status and kind.

Don't add a middleware that logs every failed dispatch: the built-in telemetry
already logs each server error at Error, with its exception. Log rejections
(4xx) yourself if you want them above Debug.

## Don't reach into the result for happy-path values

Once you've checked `IsSuccess`, prefer `Unwrap()` (sync) or
`UnwrapAsync()` (extension on `Task<OperationResult<T>>`) over `result.Value`.
Both throw `OperationException` on failure, so leaving an unwrap at the
boundary keeps the type signature honest:

```csharp
// Endpoint: keep the result, project failures
public async Task<IResult> Create(CreateNote command, ICommandDispatcher dispatcher, CancellationToken cancellationToken)
{
    OperationResult<Guid> result = await dispatcher.SendAsync(command, cancellationToken);
    return result.IsSuccess
        ? Results.Created($"/notes/{result.Value}", null)
        : result.ToProblemResult();
}

// Internal call: the caller wants the value, failure is exceptional
Guid id = await dispatcher.SendAsync(new CreateNote(...)).UnwrapAsync();
```

`Unwrap` belongs at the place where the surrounding code can't meaningfully
react to a failure status. `IsSuccess`-branching belongs everywhere else.
