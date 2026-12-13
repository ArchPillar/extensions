---
name: archpillar-commands
description: >-
  Use when structuring the write side of a .NET app or API — where create/update/delete business
  logic lives behind endpoints and background jobs, how it validates input and persisted state,
  wraps writes in a transaction, and reports not-found, conflict, forbidden, or validation failures
  to the caller — and when writing or migrating that code: commands and command handlers, a command
  dispatcher or mediator, CQRS command handling, validation rules, pipeline middleware for
  transactions, audit, or logging, batch writes, or handler tests. Applies whether
  ArchPillar.Extensions.Commands is referenced yet or you are choosing or introducing a dispatch
  approach, and any time you would otherwise reach for MediatR (IRequest, IRequestHandler,
  IPipelineBehavior, AddMediatR), FluentValidation pipeline behaviors, exceptions for expected
  failures, or a hand-rolled dispatcher.
---

# ArchPillar.Extensions.Commands

An in-process **command dispatcher for writes**. Each write is a command type with exactly one
handler; **every dispatch returns an `OperationResult` / `OperationResult<T>`** (an HTTP-aligned
status plus an RFC 7807-shaped problem) instead of throwing; cross-cutting concerns are middlewares
on one shared pipeline. It is deliberately narrower than MediatR: no queries, no notifications, no
assembly scanning, no exceptions for expected outcomes, and no reflection at dispatch.

## Install

| | |
| --- | --- |
| **Package** | `ArchPillar.Extensions.Commands` |
| **Test add-on** | `ArchPillar.Extensions.Commands.Testing` (opt-in, test projects only) |
| **Install** | `dotnet add package ArchPillar.Extensions.Commands --prerelease` |
| **Target framework** | `net10.0` (a `net9.0` project cannot reference it) |
| **License** | MIT |
| **Repo / docs** | `github.com/ArchPillar/extensions` · [docs/commands](https://github.com/ArchPillar/extensions/tree/main/docs/commands) (not indexed in Context7) |

It is a preview: `--prerelease` is required until a stable release. `ArchPillar.Extensions.Pipelines`
(the middleware contract) and `ArchPillar.Extensions.Primitives` (`OperationResult`) are
dependencies, pulled in automatically.

## The mental model (read this first)

**The everyday surface is five names:**

| You write | Its job |
| --- | --- |
| `sealed record X(…) : ICommand` or `ICommand<TResult>` | One write: status only, or status plus a value |
| `ICommandHandler<X>` / `ICommandHandler<X, TResult>`, usually via `CommandHandlerBase<…>` | `ValidateAsync` (accumulate errors), then `HandleAsync` (write, return a result) |
| `services.AddCommands()` + `AddCommandHandler<…>()` | Explicit registration, one line per command |
| `ICommandDispatcher` (scoped) | `SendAsync`, `SendBatchAsync`, `ValidateAsync`, `ValidateBatchAsync` — always an `OperationResult` |
| `IPipelineMiddleware<CommandContext>` | A cross-cutting concern applied to every command |

Namespaces: `ArchPillar.Extensions.Commands`, `ArchPillar.Extensions.Commands.Validation`
(`IValidationContext` and its helpers), `ArchPillar.Extensions.Operations` (`OperationResult`,
`OperationStatus` — not `…Primitives`), `ArchPillar.Extensions.Pipelines` (middleware).

```text
SendAsync ─► telemetry ─► dispatch validation ─► your middlewares ─► router: ValidateAsync ─► HandleAsync
             └─── built-in, always first ───┘    registration order          errors? end with the failure
```

- **Dispatch validation** ends a dispatch whose command has no registered handler (a 500
  `command_handler_missing`) before your middlewares run, and turns any exception into a result, so
  every dispatch ends with an `OperationResult` (only cancelling the dispatch's own token
  propagates, as `OperationCanceledException`).
- **Validation runs inside your middlewares**, immediately before the handler: a transaction
  middleware covers the validation reads and the handler's writes alike.

## Validate, then handle

- **`ValidateAsync(command, validation, cancellationToken)`** — every precondition, shape *and*
  persisted state. Add errors with the `IValidationContext` helpers; they accumulate and never
  throw. If any error was added the handler does not run, and the caller gets one failure: a single
  error keeps its own status and detail; a `401`/`403` discards every other error; several errors
  make a `validation` problem with `Problem.Errors` keyed by field. The failure's status: `401` /
  `403` win, otherwise the smallest status, whatever order the errors were added in.
- **`HandleAsync(command, cancellationToken)`** — the write. Return a success (`Ok()`,
  `Created(value)`, `NoContent()`, …) or a failure (`NotFound("…")`, `Conflict("…")`, …). Throwing
  `EnsureFound(entity)` / `Ensure(…)` / `throw OperationResult.NotFound("…")` produces the same
  result as returning it — a shortcut that keeps the happy path linear. Any other exception becomes
  a 500, logged once with its stack trace.

> A failure factory returns `OperationFailure`, which converts to `OperationResult<T>` but not to
> `Task<OperationResult<T>>`: return one from a typed handler only inside an `async` method.
> Successes (`Created(value)`) and every result of a no-result handler convert to their `Task`.

## Rules that are easy to get wrong — follow these exactly

These are the MediatR habits to unlearn.

1. **Commands are writes; reads and notifications are not commands.** There is no query type, no
   `INotification`, no `Publish`. Do not send a `GetOrderQuery` through the dispatcher — read with
   the `DbContext` / `IQueryable` directly in the endpoint. Work that follows a write belongs in the
   handler or a middleware (an outbox flush); there is no event bus.
2. **One `sealed record` per write, implementing exactly one of `ICommand` / `ICommand<TResult>`.**
   No `IRequest<Unit>`: a no-result command is `ICommand` and still returns an `OperationResult`.
   Commands are reference types (`where TCommand : class`); implementing both interfaces throws at
   registration; never implement `IDispatchable` directly. Lookup is by exact runtime type, so a
   record derived from a command is a different command with no handler — seal them.
3. **Expected failures are values, not exceptions.** Do not create `NotFoundException` /
   `ValidationException` or an exception-to-status middleware; return `NotFound`, `Conflict`,
   `BadRequest`, `Forbidden`, or throw an `OperationResult` as the shortcut above. The caller always
   gets a result (there is no fire-and-forget send): branch on `IsSuccess` and map `Status` +
   `Problem` to HTTP. `Unwrap()` / `UnwrapAsync()` throw `OperationException` on failure — use them
   only where a failure is truly exceptional.
4. **Register explicitly — no assembly scanning.** `services.AddCommands()` (safe to call from
   several modules: it registers each service only once), then
   `AddCommandHandler<TCommand, THandler>()` or `AddCommandHandler<TCommand, TResult, THandler>()`
   per command (handlers are `Scoped` by default). There is no `AddMediatR` /
   `RegisterServicesFromAssembly` equivalent; do not write a reflection scanner. Registering a
   command type twice: the last wins.
   A command never registered compiles and fails only when dispatched, as a 500
   `command_handler_missing`.
5. **Validation lives in the handler's `ValidateAsync`** — no FluentValidation validators, no
   validation behavior, and attributes on the command are not checked. The shape helpers capture
   the field from the argument expression (`validation.NotBlank(command.Title)` records field
   `command.Title`); pass `field:` only for a friendlier label or an indexed name. State checks
   (`Exists`, `Conflict`, `Authorize`) go here too, not at the top of `HandleAsync`: every error
   comes back at once and the reads run inside the transaction. `CommandHandlerBase` makes
   `ValidateAsync` abstract — with nothing to check, return `Task.CompletedTask`.
6. **Cross-cutting concerns are `IPipelineMiddleware<CommandContext>`, registered with
   `services.AddPipelineMiddleware<CommandContext, TMiddleware>()`.** There is no generic
   `IPipelineBehavior<TRequest, TResponse>`: one pipeline serves every command; target one with
   `context.Command is CreateOrder` or `context.CommandType`. Yours run after the built-ins, in
   registration order (before or after `AddCommands()` makes no difference). Never call Pipelines'
   `AddPipeline<CommandContext, …>()` — it replaces the command pipeline and drops the built-ins.
7. **A middleware decides from `context.Result`, because failures do not throw.** "Commit unless
   `next` threw" commits a 404 or a validation failure. Act on success only when
   `context.Result is { IsSuccess: true } && !context.IsValidateOnly`, and still roll back in a
   `catch` (an exception passes through your middleware before dispatch validation converts it).
   Retry on exceptions only: validation errors accumulate on the dispatch across `next()` calls. To
   end a dispatch early, set `context.Result` and skip `next` — any failure is accepted, but a
   success must be the command's exact result type (`OperationResult<Guid>` for `ICommand<Guid>`).
8. **Validate-only dispatch is built in** — do not duplicate validators for a dry run.
   `dispatcher.ValidateAsync(command)` / `ValidateBatchAsync(commands)` run the whole pipeline and
   the handler's `ValidateAsync`, then stop with the failure `SendAsync` would return, or a plain
   `Ok`. The result is an untyped `OperationResult` for every command shape.
9. **A batch is one dispatch with one result.** `SendBatchAsync<TCommand>(list)` /
   `SendBatchAsync<TCommand, TResult>(list)` pass through the pipeline once (one transaction, one
   span) and return one result: the success (carrying every item's value, in input order, for the
   result-bearing form) or the single failure that aborted the batch — never an outcome per item.
   Without a batch handler the router validates every item first (errors keyed `[i].field`; any
   error and nothing is handled), then handles in order and stops at the first failure. An
   `IBatchCommandHandler<…>` (`AddBatchCommandHandler`) owns validation and handling for a bulk
   write, and still requires the command's `AddCommandHandler`. No atomicity needed? Loop `SendAsync`.
   Its two methods take the whole list; the handling one is `HandleBatchAsync`, not `HandleAsync`:

   ```csharp
   public sealed class ImportProductsHandler(IProductStore store) : IBatchCommandHandler<ImportProduct>
   {
       // Replaces each item's ValidateAsync for a batch: validate every item here, keyed by index.
       public Task ValidateAsync(IReadOnlyList<ImportProduct> commands, IValidationContext validation, CancellationToken cancellationToken)
       {
           for (var i = 0; i < commands.Count; i++)
           {
               validation.NotBlank(commands[i].Sku, field: $"[{i}].Sku");
           }

           return Task.CompletedTask;
       }

       // Runs only when the whole batch validated.
       public Task<OperationResult> HandleBatchAsync(IReadOnlyList<ImportProduct> commands, CancellationToken cancellationToken)
       {
           store.AddRange([.. commands.Select(command => new Product(command.Sku, command.Name))]);
           return OperationResult.NoContent();
       }
   }
   ```

   The result-bearing form is `IBatchCommandHandler<TCommand, TResult>`, whose `HandleBatchAsync`
   returns `Task<OperationResult<IReadOnlyList<TResult>>>` with one value per item, in input order.
10. **Telemetry is built in and required — do not add logging, tracing, or metrics behaviors.**
    Every dispatch gets a span, a duration on `archpillar.commands.dispatch.duration`, and a Debug
    log line in the `CommandTelemetry.Name` category; a 5xx also logs an Error line with its
    exception. It needs `ILoggerFactory` and `IMeterFactory`: every host registers both; on a bare
    `ServiceCollection` call `services.AddLogging()` and `services.AddMetrics()`, or resolving the
    dispatcher fails.
11. **`ICommandDispatcher` is scoped.** Inject it into endpoints, handlers, and scoped services;
    from a singleton (`BackgroundService`), create a scope per unit of work. A handler may send
    another command through its injected dispatcher — that nested dispatch runs the pipeline again,
    so a transaction middleware must cope with an open transaction (see the reference below).

## Canonical example

The whole `Program.cs` of a `dotnet new web` project with the package added:

```csharp
using System.Collections.Concurrent;
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<NoteStore>();
builder.Services.AddCommands();                                            // dispatcher + telemetry
builder.Services.AddCommandHandler<CreateNote, Guid, CreateNoteHandler>(); // one line per command
builder.Services.AddCommandHandler<ArchiveNote, ArchiveNoteHandler>();
builder.Services.AddPipelineMiddleware<CommandContext, AuditMiddleware>();

WebApplication app = builder.Build();
app.Services.ValidateCommandRegistrations(); // every registered handler resolves, or startup fails

// Reads skip the dispatcher.
app.MapGet("/notes/{id:guid}", (Guid id, NoteStore store) =>
    store.Notes.TryGetValue(id, out Note? note) ? Results.Ok(note) : Results.NotFound());

// Writes: bind a request DTO, map it to the command, dispatch, map the result.
app.MapPost("/notes", async (NoteRequest request, ICommandDispatcher dispatcher, CancellationToken cancellationToken) =>
{
    OperationResult<Guid> result = await dispatcher.SendAsync(
        new CreateNote(request.Title ?? "", request.Body ?? ""), cancellationToken);
    return result.IsSuccess
        ? Results.Created($"/notes/{result.Value}", new { id = result.Value })
        : result.ToProblemResult();
});

// Dry run: the same pipeline and validation; no handler runs.
app.MapPost("/notes/validate", async (NoteRequest request, ICommandDispatcher dispatcher, CancellationToken cancellationToken) =>
{
    OperationResult result = await dispatcher.ValidateAsync(
        new CreateNote(request.Title ?? "", request.Body ?? ""), cancellationToken);
    return result.IsSuccess ? Results.NoContent() : result.ToProblemResult();
});

app.MapPost("/notes/{id:guid}/archive", async (Guid id, ICommandDispatcher dispatcher, CancellationToken cancellationToken) =>
{
    OperationResult result = await dispatcher.SendAsync(new ArchiveNote(id), cancellationToken);
    return result.IsSuccess ? Results.NoContent() : result.ToProblemResult();
});

await app.RunAsync();

public sealed record NoteRequest(string? Title, string? Body);
public sealed record Note(Guid Id, string Title, string Body, bool IsArchived);

public sealed class NoteStore
{
    public ConcurrentDictionary<Guid, Note> Notes { get; } = new();
}

public sealed record CreateNote(string Title, string Body) : ICommand<Guid>;
public sealed record ArchiveNote(Guid Id) : ICommand;

public sealed class CreateNoteHandler(NoteStore store) : CommandHandlerBase<CreateNote, Guid>
{
    public override Task ValidateAsync(CreateNote command, IValidationContext validation, CancellationToken cancellationToken)
    {
        validation.NotBlank(command.Title)          // 400, field "command.Title"
                  .MaxLength(command.Title, 120)
                  .NotBlank(command.Body);
        return Task.CompletedTask;
    }

    public override Task<OperationResult<Guid>> HandleAsync(CreateNote command, CancellationToken cancellationToken)
    {
        var note = new Note(Guid.NewGuid(), command.Title, command.Body, IsArchived: false);
        store.Notes[note.Id] = note;
        return Created(note.Id);                    // 201 carrying the id
    }
}

public sealed class ArchiveNoteHandler(NoteStore store) : CommandHandlerBase<ArchiveNote>
{
    public override Task ValidateAsync(ArchiveNote command, IValidationContext validation, CancellationToken cancellationToken)
    {
        store.Notes.TryGetValue(command.Id, out Note? note);
        validation.Exists(note, "Note not found.")  // 404, no field
                  .Conflict(note is not { IsArchived: true }, "Note is already archived."); // 409
        return Task.CompletedTask;
    }

    public override Task<OperationResult> HandleAsync(ArchiveNote command, CancellationToken cancellationToken)
    {
        store.Notes.TryGetValue(command.Id, out Note? note);
        EnsureFound(note, "Note not found.");       // throw shortcut: the same 404 as returning one
        store.Notes[command.Id] = note with { IsArchived = true };
        return NoContent();
    }
}

// Acts on a successful write, so it checks the result and the validate-only flag.
public sealed class AuditMiddleware(ILogger<AuditMiddleware> logger) : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
    {
        await next(context, cancellationToken);     // validation + handler
        if (context.Result is { IsSuccess: true } && !context.IsValidateOnly)
        {
            logger.LogInformation("Audit: {Command} succeeded", context.CommandType.Name);
        }
    }
}

public static class OperationResultHttpExtensions
{
    // OperationProblem is already shaped like RFC 7807 problem+json.
    public static IResult ToProblemResult(this OperationResult result)
        => Results.Json(result.Problem, statusCode: (int)result.Status);
}
```

`POST /notes` with a blank title returns `400` with `errors["command.Title"]`; archiving an unknown
id returns `404`; archiving twice returns `409`.

## Feature cheat-sheet

| Need | API | Notes |
| --- | --- | --- |
| Handler helpers | `CommandHandlerBase<X>` / `<X, TResult>` | `Ok`, `Created`, `Accepted` (+ `NoContent`, `NotModified` without a result); `NotFound`, `Conflict`, `BadRequest`, `Unauthorized`, `Forbidden`; `EnsureFound`, `Ensure`, `EnsureAuthorized`, `EnsureNoConflict` |
| Shape checks | `NotNull(value)`, `NotEmpty(value)`, `NotBlank(value)`, `Range(value, min, max)`, `MinLength(value, min)`, `MaxLength(value, max)`, `Matches(value, pattern)`, each chainable on `IValidationContext` | `400`; field captured automatically; `Range`/`*Length`/`Matches` add `min`/`max`/`actual`/`length`/`pattern` extensions |
| State and access checks | `Exists(entity)` `404` · `Conflict(cond)` `409` · `Authorize(cond)` `403` · `Authenticate(cond)` `401` | Top-level errors, no field |
| Custom rule | `Must(cond, type, detail, field?)` · `Require(cond, status, type, detail, field?)` | `Must` is `400`; `Require` takes 400–599, anything else throws |
| Command known only at runtime | `SendAsync(IDispatchable)` / `SendBatchAsync<IDispatchable>(list)` | Untyped result; the object is still the handler's `OperationResult<T>` |
| Value at an internal call site | `await dispatcher.SendAsync(command).UnwrapAsync()` / `result.Unwrap()` | Throws `OperationException` on failure |
| Pass a nested failure on | `nested.WithResult<TOther>()` | Failure of any type → your result type |
| Empty batch | `SendBatchAsync` → `NotModified`; `ValidateBatchAsync` → `Ok` | No handler lookup, no middleware, no span |
| Bulk write | `IBatchCommandHandler<X[, TResult]>` + `AddBatchCommandHandler<X[, TResult], THandler>()` | Owns validation (index your `field:`) and handling; all-or-nothing |
| Startup check | `app.Services.ValidateCommandRegistrations()` | Batch handler without its command handler, or a handler that cannot resolve, fails at startup |
| Export telemetry (OpenTelemetry packages) | `.WithTracing(tracing => tracing.AddSource(CommandTelemetry.Name))` · `.WithMetrics(metrics => metrics.AddMeter(CommandTelemetry.Name))` | Span `Commands.<TypeName>`, tag `command.type`; the histogram count is the throughput — add no counter |
| Broken dispatch | 500 `command_handler_missing` · `command_result_missing` · `command_result_type_mismatch` | Not registered · middleware or handler produced no result · middleware set a wrong-typed success |

## Production defaults

- Register a **transaction middleware as your first `AddPipelineMiddleware`** so it wraps
  validation and the handler; take the one in `references/middleware-and-transactions.md` (it skips
  validate-only dispatches and gives a nested dispatch a savepoint).
- Call `ValidateCommandRegistrations()` on the built provider at startup.
- Keep commands internal: endpoints bind a request DTO and map it into the command, taking ids from
  the route, so the same command serves jobs and tests without the wire shape.
- Authentication and role gates stay in ASP.NET Core (`RequireAuthorization`); "may *this* user
  change *this* entity" is `validation.Authorize(condition, detail)` in `ValidateAsync`, so it
  applies to every caller.
- Map failures with one helper (`Results.Json(result.Problem, statusCode: (int)result.Status)`) and
  choose the success shape per endpoint.

## Validate by dispatching

The cheap, high-value gate is that the container builds and every handler resolves:
`ValidateCommandRegistrations()` at startup or in a test. It cannot see a command you never
registered — that fails only at dispatch — so dispatch each command at least once in a test, through
the dispatcher rather than by calling `HandleAsync` directly (a direct call skips validation,
middlewares, and scopes). The `ArchPillar.Extensions.Commands.Testing` add-on gives a real host:

```csharp
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

public sealed class CreateNoteTests
{
    [Fact]
    public async Task SendAsync_BlankTitle_ReturnsBadRequest()
    {
        using IHost host = CommandTestHost.Create(services =>   // AddCommands() + ValidateOnBuild/ValidateScopes
        {
            services.AddSingleton<NoteStore>();
            services.AddCommandHandler<CreateNote, Guid, CreateNoteHandler>();
        });
        host.Services.ValidateCommandRegistrations();

        OperationResult<Guid> result = await host.Services.DispatchAsync(   // one fresh scope per call
            dispatcher => dispatcher.SendAsync(new CreateNote("", "body")));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
    }
}
```

`DispatchAsync` extends `IServiceProvider`, so it also works on `WebApplicationFactory.Services`.
To assert on telemetry, `new CommandActivityRecorder()` then `recorder.For<TCommand>()`; for logs
and durations use `Microsoft.Extensions.Diagnostics.Testing` (`AddFakeLogging()`,
`MetricCollector<double>`).

## NativeAOT and trimming

**Supported, and certified by CI.** The package is marked trimmable and AOT-compatible, and dispatch
uses no reflection: each `AddCommandHandler<…>` closes its generic types at the call site (no
assembly scanning, no `MakeGenericMethod`). CI publishes `samples/Commands/Commands.AotSample` as a
NativeAOT binary and runs it, covering typed, runtime-typed, nested, batch, validate-only, and
telemetry paths. The guarantee holds for your app only while registration stays explicit — a
reflection-based handler scanner gives it up.

## Packages

| Package | Add it for |
| --- | --- |
| `ArchPillar.Extensions.Commands.Testing` | Test projects: `CommandTestHost`, `DispatchAsync`, `CommandActivityRecorder` (brings `Microsoft.Extensions.Hosting`) |

> `ArchPillar.Extensions.Pipelines` (`IPipelineMiddleware<T>`, `AddPipelineMiddleware`) and
> `ArchPillar.Extensions.Primitives` (`OperationResult`, `OperationStatus`) are **dependencies** of
> the core package, pulled in automatically — not opt-in companions.

## Deeper guidance

- [`references/middleware-and-transactions.md`](references/middleware-and-transactions.md) — the
  EF Core transaction middleware (validate-only skip, savepoints for nested dispatch), and the
  recipes for audit/outbox, retry, per-command targeting, short-circuiting, and logging rejections.
- Full docs on GitHub (not in Context7):
  [getting-started](https://github.com/ArchPillar/extensions/blob/main/docs/commands/getting-started.md),
  [features](https://github.com/ArchPillar/extensions/blob/main/docs/commands/features.md),
  [recommendations](https://github.com/ArchPillar/extensions/blob/main/docs/commands/recommendations.md),
  and the design contract
  [internals/SPEC.md](https://github.com/ArchPillar/extensions/blob/main/docs/commands/internals/SPEC.md).
