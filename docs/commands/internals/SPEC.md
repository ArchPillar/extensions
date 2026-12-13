# ArchPillar.Extensions.Commands — Specification

## Goal

Provide an in-process command dispatcher that:

- Has a tiny, hard-to-misuse public surface.
- Builds on `ArchPillar.Extensions.Pipelines` for cross-cutting concerns instead of inventing a parallel mechanism.
- Returns a uniform `OperationResult` / `OperationResult<TResult>` from every dispatch — every command is awaited, never queued or discarded.
- Stays AOT/trim-safe and reflection-free at dispatch time.
- Supports validation, exceptions-as-results, telemetry, and optional batching out of the box.

Explicit non-goals:

- **No queries or events.** This is a write-only command dispatcher; reads and notifications are outside its scope.
- **No remote/transport providers.** Commands are dispatched in-process.
- **No source generators (yet).** Handler discovery is intentionally manual via DI registrations. A future `ArchPillar.Extensions.Commands.Analyzers` package will emit static registration calls.

> Despite the surface similarity, this is a focused command dispatcher — not a general-purpose request/notification mediator.

## Conceptual model

```text
                     ┌───────────────────────────────────────┐
                     │ Pipeline<CommandContext>              │
                     │                                       │
ICommandDispatcher ──► [ CommandTelemetryMiddleware ]        │
  (CommandContext)   │   ↓                                   │
                     │ [ DispatchValidationMiddleware ]      │
                     │   ↓                                   │
                     │ [ user middlewares ]                  │
                     │   ↓ (e.g. transactions)               │
                     │ [ CommandRouter ]                     │
                     │     ├─ ValidateAsync(...)             │
                     │     └─ HandleAsync(...)               │
                     └───────────────────┬───────────────────┘
                                         ▼
                       ICommandHandler<TCommand[, TResult]>
```

A single shared pipeline means cross-cutting middlewares (transactions, logging, authorization) are written once and apply to every command. Per-command targeting, when needed, happens via `if (context.Command is CreateOrder)` checks inside the middleware. Only the dispatcher creates a `CommandContext`: its constructors are internal. Every dispatch is routed by the command's runtime type (`CommandContext.CommandType`), so a command held as an `IDispatchable` — a queued job — dispatches like any other.

The two built-in middlewares always run first, in this order, whether your middlewares are registered before or after `AddCommands()`. Telemetry wraps everything. Dispatch validation makes every dispatch end with a result: it ends a dispatch that cannot run before any of your middlewares (a transaction, say) does work for it, turns throws from everything inside it into results, and fails a dispatch that ends without one.

**Validation runs inside the router**, not as a separate middleware. This is deliberate: validation that touches storage ("is this order still cancellable?") needs to read on the same transactional snapshot the handler will write against. By running validation as the first thing the terminal handler does, every user-added wrapping middleware (a transaction, a unit-of-work, a retry-with-backoff, a distributed lock) is in scope for both the validation read and the handler's write — no TOCTOU race between them.

## Type tier

```csharp
public interface IDispatchable;                         // base marker (plumbing)
public interface ICommand : IDispatchable;              // no result
public interface ICommand<TResult> : IDispatchable;     // with result (invariant TResult)
```

A command type is one command with one handler: it implements exactly one of `ICommand` and `ICommand<TResult>`. `AddCommandHandler` enforces it at registration (`GetInterfaces()` on `TCommand`, annotated `[DynamicallyAccessedMembers(Interfaces)]`, so it stays trim-safe; nothing runs at dispatch) and throws `InvalidOperationException` naming the interfaces, sorted. The batch registrations need no check of their own: a batch is only dispatchable for a command type that also has its command handler.

`TResult` is invariant. A covariant `ICommand<out TResult>` would let `SendAsync<object>(new GetName())` compile for an `ICommand<string>` — and `SendBatchAsync<GetName, object>(…)`, where `TResult` is always written by hand: the handler would run, a wrapping transaction commit, and only then the dispatcher fail to change the result's type. Invariance makes that a compile error.

Handlers mirror it:

```csharp
public interface ICommandHandler;                       // base marker (plumbing)

public interface ICommandHandler<in TCommand> : ICommandHandler
    where TCommand : ICommand
{
    Task ValidateAsync(TCommand command, IValidationContext context, CancellationToken cancellationToken)
        => Task.CompletedTask;                          // default no-op

    Task<OperationResult> HandleAsync(TCommand command, CancellationToken cancellationToken);
}

public interface ICommandHandler<in TCommand, TResult> : ICommandHandler
    where TCommand : ICommand<TResult>
{
    Task ValidateAsync(TCommand command, IValidationContext context, CancellationToken cancellationToken)
        => Task.CompletedTask;

    Task<OperationResult<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}
```

Optional batch handlers — separate from the single-command handler and self-contained: the batch handler owns both validation and processing for the batch. A batch handler is optional; the command handler is required, so a command type with only a batch handler cannot be dispatched.

```csharp
public interface IBatchCommandHandler<in TCommand> : ICommandHandler
    where TCommand : ICommand
{
    Task ValidateAsync(IReadOnlyList<TCommand> commands, IValidationContext validation, CancellationToken cancellationToken)
        => Task.CompletedTask;

    Task<OperationResult> HandleBatchAsync(IReadOnlyList<TCommand> commands, CancellationToken cancellationToken);
}

public interface IBatchCommandHandler<in TCommand, TResult> : ICommandHandler
    where TCommand : ICommand<TResult>
{
    Task ValidateAsync(IReadOnlyList<TCommand> commands, IValidationContext validation, CancellationToken cancellationToken)
        => Task.CompletedTask;

    Task<OperationResult<IReadOnlyList<TResult>>> HandleBatchAsync(IReadOnlyList<TCommand> commands, CancellationToken cancellationToken);
}
```

## Validation

Validation is part of the handler interface so validation can load entities from storage and validate against persisted state. The default `ValidateAsync` is a no-op; the optional `CommandHandlerBase<TCommand[, TResult]>` makes it abstract to nudge users into a deliberate choice.

`IValidationContext` accumulates `(field?, OperationError)` entries — each error carries its own `OperationStatus` (set by the validator) and structured `Extensions`. An error's status is a client or server error status: `ValidationContext.AddError` throws `ArgumentException` for anything outside 400–599 (`OperationStatus.IsClientError()` / `IsServerError()`), at the validator's line (a success status is never a validation error; warnings, if they come, get their own door). The **router** calls `ValidateAsync` before invoking the handler. When entries are present, the router converts them via `ValidationContextExtensions.ToFailureResult()` into an `OperationFailure` (RFC 7807 `application/problem+json` shape):

- **Status** — the leading error's: `401` and `403` win over every other status; otherwise the smallest status wins. Every status has a place (`410`, `429`, a `5xx` included), and the order the errors were recorded in does not change the status.
- **One error** describes the whole failure: the problem takes its `Type`/`Detail`/`Extensions`, and lists it under its field in `Problem.Errors` when it has one.
- **A `401` or `403`** discards every other error: an unauthenticated or unauthorized caller learns nothing about the input or the entity. The problem describes the access failure alone.
- **Several errors** make a generic problem — `Type` `validation`, `Detail` "One or more validation errors occurred." — listing every error in `Problem.Errors` keyed by field; errors without a field are listed under the empty key `""`. No single error's type or detail is promoted, so the body never contradicts its status.

The rule mirrors the order a web stack usually rejects in: who you are (401, 403), the input's shape (400), whether the target exists (404), its state (409, 412), the input's meaning (422).

`ValidationExtensions` provides composable helpers, each carrying its own default status:

| Helper | Status | Field captured | Notes |
| --- | --- | --- | --- |
| `NotNull` / `NotEmpty` / `NotBlank` | `BadRequest` | yes (via `[CallerArgumentExpression]`) | shape |
| `Range` / `MaxLength` / `MinLength` / `Matches` | `BadRequest` | yes | shape; populates `Extensions` (`min`/`max`/`actual`/`pattern`/`length`) |
| `Exists<T>` | `NotFound` | no | top-level — a non-field error; alone, its message is the problem's `Type`/`Detail` |
| `Authenticate` | `Unauthorized` | — | top-level |
| `Authorize` | `Forbidden` | — | top-level |
| `Conflict` | `Conflict` | — | top-level |
| `Must` | `BadRequest` | optional | escape hatch |
| `Require` | caller-supplied (400–599) | optional | full escape hatch; any other status throws |

All helpers return `IValidationContext` for chaining. The first parameter (the value being validated) becomes the field name automatically via `[CallerArgumentExpression]`. The top-level helpers send only their message: the source text of the condition never reaches the caller.

`context.Validation` belongs to the dispatch and accumulates across `next()` calls. A retry middleware should therefore retry on exceptions only — a validation failure is not transient, and a second pass would add its errors again.

### Validation and transactions

Validation often needs to check persisted state ("is this order still in cancellable state?", "does this customer exist?"). Those reads must happen on the same transactional snapshot the handler writes against — otherwise:

- A row read at validation time can be mutated before the handler's write, producing a TOCTOU race that turns a clean `OperationStatus.Conflict` into a generic 500 from a constraint violation.
- Validation and the handler can read at different isolation levels, disagreeing about "the same operation."

The router runs validation immediately before the handler, so any user-supplied wrapping middleware (transactions, unit-of-work, retry, distributed locks) is in scope for both halves. The trade-off: when validation fails the transaction was opened pointlessly. In practice that cost is rounding error compared to the cost of a TOCTOU bug, and `OperationException` short-circuits cleanly so the rollback path is fast. A dispatch that cannot run at all (no handler) never reaches the transaction: dispatch validation ends it first. An empty batch never enters the pipeline. A validate-only dispatch writes nothing, so the documented transaction middleware lets it through without a transaction; its validation reads run outside one, which is fine for an answer that is a snapshot anyway.

## Dispatch validation

An empty batch never gets this far: the dispatcher returns before the lookup, with `NotModified` (and an empty list for `SendBatchAsync<TCommand, TResult>`), or a plain `Ok` for `ValidateBatchAsync`. It changes nothing, so it needs no handler, runs no middleware and records no span. `SendBatchAsync<TCommand>` of an empty result-bearing batch returns a plain `NotModified`, not a typed empty list: no handler ran, so there is no result type to build one from; `WithResult` or a cast to the typed list throws, and `SendBatchAsync<TCommand, TResult>` is the door for a typed answer.

The dispatcher looks the command type's registration up when it creates the context (one registry lookup per dispatch, before the pipeline, so the telemetry middleware already has the registration's span name), and the context carries it, or `null`. `DispatchValidationMiddleware` validates the dispatch itself, not the command. On the way in:

1. A context with no registration → the dispatch ends with a 500 `command_handler_missing`. When only a batch handler is registered, the detail says the batch handler is optional and names the command handler interface to register (`ICommandHandler<TCommand>` or `ICommandHandler<TCommand, TResult>`).
2. Otherwise it calls `next`.

With a registration on the context, `context.Result` checks every value it is given. Before your middlewares run, only failures are written (by dispatch validation). A failure of any shape is accepted. A success whose type is not the command's result type (`OperationResult`, `OperationResult<TResult>`, or `OperationResult<IReadOnlyList<TResult>>` for a batch) makes the setter throw an `OperationException` carrying the 500 `command_result_type_mismatch` failure. The bug surfaces at the middleware that wrote it; the user middlewares wrapping it see an exception, not a success, so a transaction rolls back; dispatch validation turns it back into the failure for the caller. Only user middlewares can write such a value: the router's results are typed by the handler interfaces, and the built-in middlewares write only failures. A [validate-only dispatch](#validate-only-dispatch) is exempt from the check: the router ends it with a plain `Ok` whatever the command's result type, and the caller receives a plain `OperationResult`.

On the way out, a dispatch with no result (a middleware returned without calling `next` and without setting `context.Result`) gets a 500 `command_result_missing`. A handler that returns `null` never gets this far: the router fails it first (see [Result transport](#result-transport-and-exceptions)).

A known limit: a middleware that sets a wrong-typed success *outside* a transaction middleware, after that transaction committed, cannot undo the commit. The caller still gets the 500.

## Result transport and exceptions

`CommandContext.Result` (`OperationResult?`) is the slot middlewares populate. The router writes the handler's return value — a handler that returns `null` is a coding error, and the router writes a 500 `command_result_missing` naming the handler and the method instead (with the item's `index` in a batch), so the middlewares wrapping it see a failure to roll back on. (A handler that returns a `null` *task* fails with an exception, which dispatch validation turns into a 500 like any throw.) Dispatch validation writes an `OperationResult` synthesized from any thrown exception:

- `OperationException` carrying a failure (thrown via `throw OperationResult.NotFound(...)` or `Unwrap()`) → its carried `Result`, with the `Problem` body intact — even when it is an `OperationResult<TOther>` from a nested dispatch.
- `OperationException` carrying a success → treated as an unhandled exception: `OperationResult.Failed(ex)`.
- `OperationCanceledException` when the dispatch's token is cancelled → re-thrown. Any other `OperationCanceledException` — an `HttpClient` timeout inside a handler, a token the handler made — is not a cancellation of the dispatch: an unhandled exception, `OperationResult.Failed(ex)` (500).
- Any other exception → `OperationResult.Failed(ex)` (status 500, `Exception` captured at the top level, `Problem.Detail = ex.Message`).

Dispatch validation and the `Result` setter guarantee the dispatcher a result whose success has the command's result type. The typed `SendAsync<TResult>` and `SendBatchAsync<TCommand, TResult>` return it through `WithResult<T>()`: a typed success as is, any failure lifted into the caller's result type. `SendAsync(IDispatchable)` and `SendBatchAsync<TCommand>` return it untyped, as it is.

Inside, the registrations pass results as `ValueTask<OperationResult>`, each awaited once, at once, and the router writes a single command's result to the context itself (the batch path passes `ValueTask`s up to the method that writes): when the handler completes synchronously, nothing between it and the dispatcher allocates a task. Each awaiting layer becomes a boxed state machine once the handler suspends, so the router's terminal `HandleAsync` hands the dispatch to its path without awaiting it. The public signatures stay `Task`. A handler's `ValidateAsync` returns a non-generic `Task`, which costs nothing when it completes synchronously and boxes the same as a `ValueTask` when it suspends. `HandleAsync` and `SendAsync` would save only when the handler completes synchronously, which a service's write rarely does, and would hand every handler author and every caller `ValueTask`'s await-once rule.

## Registrations and the registry

Each `AddCommandHandler<TCommand[, TResult], THandler>` adds:

- The typed `ICommandHandler<TCommand[, TResult]>` service registration, with the lifetime you choose.
- A singleton `CommandRegistration` (`CommandHandlerRegistration<TCommand[, TResult]>`): the command type's adapter. It resolves the handler and the optional batch handler, casts the untyped command to `TCommand` and hands a batch handler a typed read-only view of the untyped list (`TypedBatch<TCommand>`, which casts each item), composes item-by-item batch results, and knows the result type a success must have. It also owns the command type's span name (`Commands.<Name>`), built once. All generic types are closed at registration, so dispatch uses no reflection and stays AOT/trim-safe.

`AddBatchCommandHandler<TCommand[, TResult], THandler>` adds the typed batch handler service and a `BatchHandlerRegistration(CommandType, CommandHandlerType)` record. The batch handler is resolved through the command's `CommandRegistration`; the record exists so the missing-handler message and startup validation can name the command handler a batch-only registration still needs.

`CommandRegistry` holds both enumerations. `TryGet(commandType)` scans the registrations on first lookup and caches the answer in a `ConcurrentDictionary`; when a command type is registered more than once, the last registration wins, as it does for services. Host startup stays proportional to the commands actually dispatched.

`ValidateCommandRegistrations()` (extension on `IServiceProvider`) is the opt-in startup check. It fails when a batch handler is registered without its command handler (with the dispatch's wording), then resolves every command handler and batch handler from one fresh scope, so a missing constructor dependency surfaces at startup with the command type in the message.

## Batch dispatch

`SendBatchAsync<TCommand[, TResult]>(commands)` returns a single `OperationResult` (or `OperationResult<IReadOnlyList<TResult>>` for the result-bearing form). Either the whole batch ran and succeeded, or it produced a single failure that aborted it. `TCommand` is constrained to `class`; the one-arity form takes any `IDispatchable`, so a list of queued jobs dispatches, and a result-bearing batch comes back untyped (the object is still `OperationResult<IReadOnlyList<TResult>>`).

A batch carries one command type: the runtime type its items share. The dispatcher checks it at the call, after the copy, and throws `ArgumentException` (`ParamName` `commands`) naming the first item of another type and the first item's type. A typed list of a derived command type is looked up by the derived type, and fails the same way without its own handler: commands are not meant to be inherited.

The dispatcher copies the caller's list once into a `TCommand[]` (a `null` item throws `ArgumentNullException` naming its index), so the list cannot change under an async dispatch. Every non-empty batch runs through `Pipeline<CommandContext>` exactly once, with a `CommandContext` carrying the whole array (`BatchCommands` populated, `Command` `null`). Wrapping middleware (telemetry, dispatch validation, transactions, retry) sees one outer pass covering the whole group; one transaction commits or rolls back the entire batch, one activity records `command.batch.size`, dispatch validation catches any throw from across it.

Inside the router, two paths are chosen by registration:

- **Batch handler registered.** The router calls the batch handler's `ValidateAsync(IReadOnlyList<TCommand>, IValidationContext, …)`, and on success its `HandleBatchAsync(IReadOnlyList<TCommand>, …)`. The single-command `ICommandHandler<TCommand>.ValidateAsync` is *never* consulted on this path — the batch handler owns the rules, including any per-item checks (typically with index-keyed field names on the shared `IValidationContext`). All-or-nothing: if any validation entry was added, the handler is not invoked and the validation failure is the result. On success, the handler's return value is the result.
- **No batch handler.** The router resolves the command handler once and works in two passes:
  1. **Validate every item.** Each item's `ValidateAsync` receives its own view of the dispatch's validation context: the validator sees only that item's errors, and each error lands on `context.Validation` keyed by the item's index — `[2].field`, or `[2]` for an error with no field. Every entry is index-keyed, so every message is in `Problem.Errors`; the failure follows the [validation rules](#validation) — one error describes it, a `401`/`403` discards the rest, several make the generic `validation` problem. Any error stops the batch before an item is handled.
  2. **Handle every item.** Handling stops at the first failure, which is returned with an `index` extension naming the failed item (it replaces an `index` extension the handler set; a failure with no `Problem` gets one from its status). Items already handled are not rolled back unless your wrapping middleware does it (e.g. a transaction middleware seeing the failed result).

  On full success the result's status is the one every item returned, or `Ok` when they differ; the result-bearing form carries every item's value in input order.

## Validate-only dispatch

```csharp
Task<OperationResult> ValidateAsync(IDispatchable command, CancellationToken cancellationToken = default);
Task<OperationResult> ValidateBatchAsync<TCommand>(IReadOnlyList<TCommand> commands, CancellationToken cancellationToken = default)
    where TCommand : class, IDispatchable;
```

A validate-only dispatch asks whether a dispatch would be accepted. It is the same dispatch with `CommandContext.IsValidateOnly` set (`internal init`: middlewares read it, nothing outside the dispatcher sets it):

- The whole pipeline runs — telemetry, dispatch validation (with its exception handling), your middlewares — because validators need the same ambient setup a real dispatch gives them (authentication, tenant, locks, exception mapping).
- Dispatch validation is unchanged: a missing registration is the same 500 `command_handler_missing`. An empty batch is valid: `ValidateBatchAsync` returns a plain `Ok` before the lookup, without entering the pipeline.
- The router validates exactly as for `SendAsync` / `SendBatchAsync` — the batch handler's `ValidateAsync`, or every item's with index-keyed errors — and ends there, with the validation failure or a plain `OperationResult.Ok()`. No `HandleAsync` / `HandleBatchAsync` runs.
- The result is a plain `OperationResult` for every command shape: there is no value to carry. The `Result` setter's type check does not apply (see [Dispatch validation](#dispatch-validation)); a typed success a middleware sets is returned as it is.
- One `ValidateAsync(IDispatchable)`, not an `ICommand` / `ICommand<TResult>` pair: both would return the same plain result.

**Middlewares opt out by checking the flag.** A middleware that acts on a successful dispatch — commits a transaction, writes an audit record, stores an idempotency key, flushes an outbox, publishes events — checks `IsValidateOnly`, or it misfires on a validate-only `Ok`. The documented transaction middleware skips validate-only dispatches: nothing is written.

Known limits:

- A validate-only `Ok` is a snapshot. `SendAsync` validates again, and the state can change in between.
- `Commands.Http` (future): the forwarding handler's `ValidateAsync` is a no-op because validation runs on the worker, so a validate-only dispatch of a forwarded command must reach the worker's validation. A design point for that package.

## Default DI registrations

`AddCommands()` registers, with `TryAdd` so a second call changes nothing:

| Lifetime | Registration |
| --- | --- |
| Singleton | `CommandRegistry` |
| Scoped    | `ICommandDispatcher` → `CommandDispatcher` |
| Singleton | `CommandInstrumentation` |
| Singleton | `CommandTelemetryMiddleware` |
| Singleton | `DispatchValidationMiddleware` |
| Scoped    | `CommandRouter` |
| Scoped    | `Pipeline<CommandContext>`, composed explicitly |

The pipeline is composed in `AddCommands`, not by registration order: the two built-in middlewares (registered as their concrete types, not as `IPipelineMiddleware<CommandContext>`), then every `IPipelineMiddleware<CommandContext>` you register, in registration order, then the router. Validation is **not** a middleware — it runs inside the router so user middlewares (transactions, locks, retry) wrap both validation and the handler.

Calling Pipelines' `AddPipeline<CommandContext, …>()` after `AddCommands()` replaces the composed pipeline and drops the built-in middlewares. Add command middlewares with `AddPipelineMiddleware<CommandContext, TMiddleware>()` instead.

## Telemetry

`CommandTelemetry.Name = "ArchPillar.Extensions.Commands"` names the activity source, the meter and the logger category; `CommandTelemetry` also holds the tag and instrument names, and nothing else. Two internal types record a dispatch:

- `CommandInstrumentation`, a singleton per container, owns the producers and decides *how* a dispatch is recorded on each. It creates the activity source, gets the meter from the container's `IMeterFactory` and creates the duration histogram on it, and creates the logger. The container disposes it, and with it the activity source and the meter (a no-op for the default factory, which disposes its meters itself). It requires an `ILoggerFactory` and an `IMeterFactory`; a missing one fails `ValidateOnBuild`, naming it.
- `CommandTelemetryMiddleware`, the first built-in, decides *when*: it starts the span, takes the start timestamp, awaits the inner chain and records the outcome. It never changes the result. It always awaits the inner chain: there is no unobserved fast path, because running without telemetry is treated as a misconfiguration; the cost is one suspended async step on a handler that awaits.

Activities are started on the Commands-owned `ActivitySource` (one per container; listeners match it by name) so subscribers can opt in to command dispatches without also receiving every other pipeline's activities. The activity is named after the command's runtime type and always carries `command.type` (its full name; the tag name is the public constant `CommandTelemetry.CommandTypeTag`) and, in batch dispatches, `command.batch.size`; a validate-only dispatch adds `command.validate_only` = `true` (the span name is the same). Failures are recorded back onto the activity: when dispatch validation absorbs a throw or ends the dispatch, or the router writes a failure result, the middleware reads `context.Result` after the inner chain returns (dispatch validation guarantees one) and marks the activity as `Error` with the failure detail (plus a `command.status` tag); a result that carries an exception adds an `exception` event (`Activity.AddException`). An exception that aborts the dispatch — only its own cancellation, since dispatch validation converts every other — records the exception event and the `Error` status, is measured and logged at Debug (below), then propagates. The middleware records the two endings in two places rather than in a `finally`, because an aborted dispatch has no result to record. A command dispatched from inside a handler gets its own activity, a child of the outer one. The span name comes from the registration, built once per command type (a command with no registration builds it per dispatch, on the failure path).

Logs go through `CommandLog`, source-generated by `[LoggerMessage]`; only this middleware logs. Event 1 `DispatchEnded` (Debug) is written for every dispatch that ends with a result, with the command type, the dispatch kind (`command`, `batch`, `validation`, `batch validation`), the elapsed milliseconds and the status. Event 3 `DispatchAborted` (Debug) is written instead for a dispatch its cancellation aborts, with the exception's full type name where the status would be; a cancellation is not a failure, so it is never logged as an error. Event 2 `DispatchFailed` (Error) is written for a 5xx result, with the problem detail (the status name for a result built by hand without one, as on the span) and the result's exception: the one place the stack trace of an exception turned into a 500 is logged. It is logged once: a nested dispatch's failure reaches the dispatches around it carrying the same exception, so the first `DispatchFailed` marks it in `Exception.Data` and later ones leave it out, logging only their own failure. A 4xx is a business outcome and gets only the Debug line.

Metrics: one histogram, `archpillar.commands.dispatch.duration` (`CommandTelemetry.DispatchDuration`), in seconds, with the ASP.NET Core `http.server.request.duration` boundaries as bucket advice. Each measurement carries `command.type`, `command.status` (the status number, boxed once per status so recording allocates nothing) and `command.dispatch.kind` (the same values as the log line). An aborted dispatch has no status: its measurement carries `error.type` (`CommandTelemetry.ErrorTypeTag`, the exception's full type name) instead, OpenTelemetry's convention for an operation that ended with an exception, as `http.client.request.duration` does for a cancelled request. A batch is one measurement, and so is an aborted dispatch, so throughput and latency include cancellations. The histogram's count is the throughput, so there is no separate counter. Being per container, the instrument appears when the middleware is first built and exports nothing before the first dispatch; tests collect only their own host's measurements. A timestamp is taken only when the histogram has a listener or Debug logging is enabled.

## Testing

`ArchPillar.Extensions.Commands.Testing` is an add-on for consumers' tests, with no test-framework dependency and a runtime dependency on `Microsoft.Extensions.Hosting`:

- `CommandTestHost.Create(Action<IServiceCollection>)` builds an `IHost` with `AddCommands()`, the caller's registrations, and service-provider validation turned on (`ValidateScopes`, `ValidateOnBuild`). The host registers logging and metrics, which telemetry requires; tests assert on log lines with `AddFakeLogging()` and on durations with `MetricCollector<T>` (both `Microsoft.Extensions.Diagnostics.Testing`) rather than recorders of this package's own.
- `IServiceProvider.DispatchAsync(Func<ICommandDispatcher, Task<TResult>>)` runs one dispatch in a fresh async scope.
- `CommandActivityRecorder` listens to `CommandTelemetry.Name` while it is alive; `For<TCommand>()` filters the stopped activities by the `CommandTypeTag` tag, so it is safe under parallel tests and tells apart same-named commands in different classes.

The library's own tests use the package, so it is exercised on every build.

## Cancellation

`CancellationToken` flows through every middleware and into the handler. Cancelling the dispatch is not converted to a result: the `OperationCanceledException` propagates unchanged so the host can react. An `OperationCanceledException` thrown while the dispatch's token is not cancelled (a timeout) is a 500 like any other unhandled exception. An item-by-item batch checks the token before validating and before handling each item, so a cancelled batch stops before its next item.

## Error-handling rules

- A handler may `return OperationResult.Failed(...)` or `throw OperationResult.Failed(...)`. Both produce the same outcome to the caller.
- Throwing any non-`OperationException` exception, or an `OperationException` carrying a success, produces `OperationResult.Failed(ex)` with status 500.
- A broken dispatch is a 500 with its own problem type:

  | Problem type | Cause |
  | --- | --- |
  | `command_handler_missing` | No command handler is registered for the command type (the detail says so when only a batch handler is). |
  | `command_result_missing` | A middleware returned without calling `next` and without setting `context.Result`, or a handler returned `null` (the detail names the handler and the method). |
  | `command_result_type_mismatch` | A middleware set `context.Result` to a success of the wrong type. |

- Opt into `ValidateCommandRegistrations()` to surface unresolvable handler dependencies and batch-only registrations at startup instead of at dispatch. It sees only what was registered: a command type with no registration surfaces only at dispatch, as `command_handler_missing`.

## What this library deliberately does not do

- **No request/query types.** This library is command-only by design; introducing query types would push it toward a generic request dispatcher with a much broader surface — an explicit non-goal.
- **No streams or generators.** Commands are unary. Streaming belongs in domain-specific code.
- **No `Send` overload that ignores the result.** Every dispatch produces an outcome; ignoring it is the caller's choice.
- **No command inheritance.** A command is looked up by its exact runtime type: a type derived from a command is a different command, with no handler unless it registers one. A future analyzer recommends sealed command types.
