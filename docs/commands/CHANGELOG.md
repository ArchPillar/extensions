# Changelog — ArchPillar.Extensions.Commands

Notable behaviour changes between revisions of the in-development branch.
This is *not* a published-package release log — there is no published
release yet. It exists so reviewers tracking the branch can spot semantic
shifts that the type signatures alone don't reveal.

## Unreleased

### Added

- **`CommandHandlerBase<TCommand>.NotModified()`** returns a successful
  `NotModified` result: the command changed nothing.
- **Dispatch by the command's runtime type.** `SendAsync(IDispatchable)`
  dispatches any command, result-bearing or not, by its runtime type; for a
  result-bearing command the result object is the handler's
  `OperationResult<TResult>`. `SendBatchAsync<TCommand>` accepts any
  `IDispatchable` element type, so a list of `IDispatchable` (queued jobs)
  dispatches too. A command typed as `ICommand<TResult>` at the call still
  binds to the typed overloads.
- **Validate-only dispatch.** `ICommandDispatcher.ValidateAsync(IDispatchable)`
  and `ValidateBatchAsync<TCommand>(IReadOnlyList<TCommand>)` run the same
  pipeline and the same validation as `SendAsync` / `SendBatchAsync` and stop
  before any handler handles the command: the failure the real dispatch would
  return, or a plain `Ok`. `CommandContext.IsValidateOnly` tells middlewares;
  one that acts on a successful dispatch (commit, audit, outbox, events)
  checks it. The span carries `command.validate_only` = `true`. A custom
  `ICommandDispatcher` implementation must add the two methods.
- **`ArchPillar.Extensions.Commands.Testing`**, an add-on for your tests:
  `CommandTestHost.Create` (a real host with `AddCommands()` and scope
  validation), the `IServiceProvider.DispatchAsync` extension (one
  dispatch per scope), and `CommandActivityRecorder` (command activities,
  filtered by command type). Depends on `Microsoft.Extensions.Hosting`.
- **A dispatch duration metric.** Every dispatch records its duration, in
  seconds, on the `archpillar.commands.dispatch.duration` histogram
  (`CommandTelemetry.DispatchDuration`), on the meter named
  `CommandTelemetry.Name`, tagged with `command.type`, `command.status` and
  `command.dispatch.kind` (`CommandTelemetry.DispatchKindTag`). A cancelled
  dispatch is measured too, with `error.type` (the exception's full type name)
  in place of the status. Its count is the throughput. Bucket advice follows
  ASP.NET Core's request duration.
- **Command logs.** The telemetry middleware logs every dispatch in the
  `ArchPillar.Extensions.Commands` category through source-generated
  `[LoggerMessage]` methods: event 1 `DispatchEnded` (Debug: command type,
  dispatch kind, elapsed milliseconds, status) for every dispatch that ends
  with a result, event 2 `DispatchFailed` (Error, with the result's exception)
  for a 5xx, and event 3 `DispatchAborted` (Debug, with the exception's type)
  for a cancelled dispatch.
  The stack trace of an exception turned into a 500 is now logged, once: an
  outer dispatch that fails with a nested dispatch's exception logs its
  Error line without it.
- **Tag-name constants on `CommandTelemetry`**: `CommandTypeTag`
  (`"command.type"`, the full name of the command's runtime type, on every
  dispatch's span and measurement), `StatusTag` (`"command.status"`),
  `ErrorTypeTag` (`"error.type"`, a cancelled dispatch's measurement), `BatchSizeTag`
  (`"command.batch.size"`) and `ValidateOnlyTag`
  (`"command.validate_only"`).

### Breaking changes

- **`AddCommands()` requires logging and metrics.** Telemetry needs an
  `ILoggerFactory` and an `IMeterFactory` from the container. Every host
  registers both; a bare `ServiceCollection` must call `AddLogging()` and
  `AddMetrics()`, or `ValidateOnBuild` fails naming the missing one (without
  it, the first dispatch fails). The package now depends on
  `Microsoft.Extensions.Logging.Abstractions`; `IMeterFactory` comes from the
  BCL (`System.Diagnostics.Metrics`).
- **`CommandActivitySource` is now `CommandTelemetry`.** It names all of
  Commands' telemetry; `Name` is unchanged (`"ArchPillar.Extensions.Commands"`),
  so `AddSource(CommandTelemetry.Name)` subscribes to the same spans.
- **`SendAsync(ICommand)` is now `SendAsync(IDispatchable)`, and
  `SendBatchAsync<TCommand>` constrains `TCommand` to `class, IDispatchable`**
  (it was `class, ICommand`). Calls compile unchanged; a custom
  `ICommandDispatcher` implementation must change both.
- **`ICommand<TResult>` is invariant** (it was `ICommand<out TResult>`).
  The variance let `SendAsync<object>(command)` or
  `SendBatchAsync<TCommand, object>(…)` compile for a command of a narrower
  result type: the handler ran and a wrapping transaction committed before
  the dispatcher threw. Those calls are now compile errors; ask for the
  command's own result type.
- **A command type must be exactly one command.** `AddCommandHandler`
  throws `InvalidOperationException` when the command type implements
  more than one of `ICommand` and `ICommand<TResult>` (for example both,
  or `ICommand<int>` and `ICommand<string>`). `TCommand` gains
  `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)]`
  on both `AddCommandHandler` overloads, so your own generic wrapper
  around `AddCommandHandler<T, …>` gets IL2091 until it annotates its `T`
  the same way.
- **Renamed the plumbing markers.** `IRequest` is now `IDispatchable`, and
  the non-generic `IRequestHandler` marker is now `ICommandHandler`. Your
  commands implement `ICommand` / `ICommand<TResult>` as before; only code
  that named the markers directly changes.
- **`CommandContext` constructors are internal.** Only the dispatcher
  creates a context; middlewares receive it.
- **`CommandContext.BatchResults` is removed.** An item-by-item batch now
  composes its result in the router, so the per-item results are no
  longer exposed on the context.
- **The built-in middlewares are internal, and there are two.**
  The telemetry middleware (`CommandTelemetryMiddleware`, formerly the
  public `CommandActivityMiddleware`) is internal, and `ExceptionMiddleware` is
  gone: dispatch validation now turns exceptions into results.
  `AddCommands()` composes the pipeline itself: the
  built-in middlewares run first whatever the registration order, then
  your `IPipelineMiddleware<CommandContext>` registrations in order.
  Calling Pipelines' `AddPipeline<CommandContext, …>()` after
  `AddCommands()` replaces the composed pipeline and drops the built-ins.
- **`Authenticate`, `Authorize` and `Conflict` no longer take or send the
  condition's source text.** The `rule` parameter is gone; the failure
  carries only your message.
- **`SendBatchAsync` requires `TCommand : class`.** Both overloads gained
  the `class` constraint.

### Behaviour changes

- **A batch is looked up by its items' runtime type**, which they must all
  share (it was the list's element type). A batch mixing command types
  throws `ArgumentException` at the call. A typed list whose items are a
  derived command type is looked up by the derived type: without its own
  handler it fails as `command_handler_missing` (it used to run the base
  type's handler).
- **`SendBatchAsync(list)` of result-bearing commands compiles without type
  arguments** and returns an untyped `OperationResult` (it was a compile
  error); write `SendBatchAsync<TCommand, TResult>` for the typed list.
- **Commands no longer uses `ConfigureAwait(false)`.** Under a
  `SynchronizationContext` (WPF, WinForms, MAUI, Blazor) middleware and
  handler code now continues on the context the dispatch started on, as
  your own awaits do. ASP.NET Core and worker hosts have no such context,
  so nothing changes there.
- **Only cancelling the dispatch propagates as cancellation.** An
  `OperationCanceledException` thrown while the dispatch's token is not
  cancelled — an `HttpClient` timeout inside a handler — is now a 500 like
  any unhandled exception (it used to escape the dispatch as an exception).
- **Every dispatch method throws `ArgumentNullException` at the call.** The
  typed `SendAsync<TResult>` and `SendBatchAsync<TCommand, TResult>` used to
  throw it from the returned task.
- **A dispatch resolves its handler once.** The router resolves the command
  handler (or batch handler) once per dispatch and uses it for validation
  and handling, so a transient handler validates and handles on the same
  instance (it used to be resolved twice).
- **A validation failure's status comes from its errors: `401` and `403`
  first, otherwise the smallest.** The precedence list
  (`401 > 403 > 404 > 409 > 412 > 400 > 422`) and its default of `400` are
  gone. A failure made only of `422` errors is now a `422` (it was `400`);
  only `410`, `429` or a `5xx` → that status (it was `400`); a `404`, `409`
  or `412` together with a `400` → `400` (it was the `404`/`409`/`412`).
- **The validation problem body follows the errors.** One error gives the
  problem its type and detail — a single field error too (it was
  `validation`). Several errors give a generic `validation` problem listing
  them all; errors without a field are listed under the key `""` (only the
  top one used to be promoted and the rest dropped). A `401`/`403` failure
  carries the access error alone (field errors used to be listed with it).
- **A validation error whose status is not a client or server error
  (400–599) throws** `ArgumentException` from `ValidationContext.AddError`
  (and so from `Require`); it used to be reported as a `400`.
- **A missing handler is a `command_handler_missing` failure.** A new
  built-in dispatch validation middleware, after telemetry, finds the
  command's registration before your
  middlewares run. No handler → a 500 with problem type
  `command_handler_missing` (previously an `InvalidOperationException`
  surfaced as a generic 500). When only a batch handler is registered,
  the detail says the command handler is still required.
- **A dispatch must end with a usable result.** A middleware that returns
  without calling `next` and without setting `context.Result` produces a
  500 `command_result_missing`. Setting `context.Result` to a success of
  the wrong type throws an `OperationException` at once, so the
  middlewares wrapping the writer see an exception (a transaction rolls
  back), and the caller gets a 500 `command_result_type_mismatch`.
  Failures of any shape pass through. The dispatcher's synthesized "no
  result" 500s are gone.
- **A handler that returns `null` is a 500 `command_result_missing`**
  whose detail names the handler and the method, written by the router so
  the middlewares wrapping it see the failure (a transaction rolls back).
  In an item-by-item batch the failure carries the item's `index`;
  previously that path failed with a `NullReferenceException` and the
  others blamed a middleware.
- **An `OperationException` carrying a success is an unhandled
  exception** (a 500), instead of being returned as the result.
- **An empty batch returns `NotModified`** (it was `NoContent`), with an
  empty list for `SendBatchAsync<TCommand, TResult>`, and `ValidateBatchAsync`
  answers a plain `Ok`. The dispatcher returns before looking up a handler,
  so an empty batch needs none (an empty list of `IDispatchable` included),
  and, as before, runs no middleware and records no span. The untyped
  `SendBatchAsync` of an empty result-bearing batch returns a plain
  `NotModified`: `WithResult` or a cast to the typed list throws, so use
  `SendBatchAsync<TCommand, TResult>` for a typed answer.
- **`NotModified` and every other 3xx status are successes** (Primitives:
  `OperationResult.IsSuccess` now covers 200–399). A handler returning
  `NotModified` leaves the span status unset and lets a transaction
  middleware commit; a middleware that sets a plain 3xx result on a
  result-bearing dispatch now fails the result type check, like any other
  success of the wrong type.
- **An item-by-item batch validates every item before handling any.**
  Without a batch handler, each item's errors are collected on
  `context.Validation` keyed by the item's index (`[2].field`, or `[2]`
  for an error with no field), each item's validator sees only its own
  errors, and no item is handled if any is invalid. Previously each item
  was validated and handled in turn, stopping at the first invalid item
  after earlier items were already handled.
- **A handler failure in an item-by-item batch carries an `index`
  extension** naming the failed item. Cancellation is checked before
  each item.
- **An item-by-item batch keeps the items' shared status.** On success
  the batch reports the status every item returned (`Created` when every
  item created something), or `Ok` when they differ.
- **The batch is copied once.** `SendBatchAsync` copies the caller's list
  before dispatching, so the batch handler receives a copy, and a `null`
  item throws `ArgumentNullException` naming its index.
- **`ValidateCommandRegistrations()` covers batch handlers.** It fails
  when a batch handler is registered without its command handler, and
  resolves every batch handler alongside its command handler.

- **Batch dispatch now always runs through the pipeline as a single outer
  pass — including the no-batch-handler case.** Previously
  `SendBatchAsync` without a registered batch handler invoked
  `SendAsync` per item, giving each command its own pipeline pass and
  its own wrapping middleware execution (so a `TransactionMiddleware`,
  for instance, opened N transactions). It now constructs one batch
  `CommandContext` and runs the pipeline once; the router iterates the
  input list internally and calls the per-command
  `ICommandHandler<TCommand>` for each item. One transaction wraps the whole
  batch, one activity records `command.batch.size`, and the exception
  middleware catches throws from across the batch.

  *Migration:* if you depend on per-item middleware execution
  (per-item transactions, per-item retry budgets, per-item activities),
  fan out yourself with `SendAsync` in a `foreach` instead of calling
  `SendBatchAsync` — the fall-through behaviour the dispatcher used
  to provide.

- **Batch shape is now all-or-nothing at the validation gate.**
  `IBatchCommandHandler<TCommand>` gains a default-no-op
  `ValidateAsync(IReadOnlyList<TCommand>, IValidationContext, …)`. The
  batch handler owns validation across the whole list; if any
  validation entry is recorded, `HandleBatchAsync` is not invoked.
  Per-command `ICommandHandler<TCommand>.ValidateAsync` is no longer
  consulted on the batch-handler path.

- **`SendBatchAsync` return shape collapsed.**
  `SendBatchAsync<TCommand>` now returns `Task<OperationResult>`;
  `SendBatchAsync<TCommand, TResult>` returns
  `Task<OperationResult<IReadOnlyList<TResult>>>`. Either the batch
  ran and produced its result, or it produced one failure that aborted
  it. The previous `IReadOnlyList<OperationResult>` shape with
  per-item failure markers (`batch_rejected` for would-have-been-valid
  items) is gone.

### Telemetry

- **The activity source is created per container** and disposed with it,
  together with the meter, by the container's telemetry singleton. Listeners
  match it by name, as before.
- **The telemetry middleware always observes.** It used to pass through
  when no listener was attached; it now always awaits the pipeline, since it
  also logs. On a handler that awaits, that is one more suspended async step
  when nothing listens.
- **A result that carries an exception adds an `exception` event to the
  span** (type, message, stack trace). An exception that escapes the
  dispatch — its own cancellation — still records the event and the `Error`
  status, now through `Activity.AddException`, without the deprecated
  `exception.escaped` tag. It is also measured and logged at Debug (see the
  metric and the logs above).
- **The span name is built once per command type.** It used to be built on
  every dispatch, even with no listener attached, so the documented
  zero-allocation pass-through allocated the name (64–72 B per dispatch).
  The dispatcher now finds the command's registration before the pipeline
  runs, and the registration carries the name.
- `CommandActivityMiddleware` now reads `context.Result` after the
  inner chain returns and marks the activity `Error` with the failure
  detail when it sees a failure result (plus a `command.status` tag).
  Previously the inner `ExceptionMiddleware` absorbed throws into
  `context.Result`, which meant the outer activity middleware always
  saw "success" and recorded successful activities for failed
  dispatches.
