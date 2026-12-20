# ArchPillar.Extensions.Commands.Testing

Test helpers for [ArchPillar.Extensions.Commands](https://github.com/ArchPillar/extensions/tree/main/docs/commands): a real `IHost` for your handlers and middlewares, one dispatch per scope, and a recorder for command activities. Works with any test framework.

## Why?

A command's behaviour lives in the composition around it: the pipeline, your middlewares, the DI lifetimes, the scope a dispatch runs in. Testing a handler by calling `HandleAsync` directly skips all of that. These helpers run the real dispatcher on a real host, with scope and build validation of the service provider turned on, so a test sees what production sees and catches lifetime mistakes production would hit.

## Quick Start

```csharp
using ArchPillar.Extensions.Commands.Testing;

using IHost host = CommandTestHost.Create(services =>
{
    services.AddCommandHandler<CreateOrder, Guid, CreateOrderHandler>();
    services.AddPipelineMiddleware<CommandContext, TransactionMiddleware>();
});

OperationResult<Guid> result = await host.Services.DispatchAsync(
    dispatcher => dispatcher.SendAsync(new CreateOrder("alice", 3)));
```

## What you get

- **`CommandTestHost.Create(configure)`** — builds an `IHost` with `AddCommands()`, your registrations, and scope validation on build (a singleton capturing a scoped service fails at once).
- **`services.DispatchAsync(dispatcher => …)`** — an `IServiceProvider` extension that dispatches in a fresh scope, the way a request does; works on a test host's `Services` or on `WebApplicationFactory.Services`.
- **`CommandActivityRecorder`** — records the command activities that stop while it is alive; `For<TCommand>()` returns those of one command type, matched by its full type name, so parallel tests and same-named commands in other classes don't interfere.

```csharp
using var recorder = new CommandActivityRecorder();
await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateOrder("", 0)));

Activity activity = Assert.Single(recorder.For<CreateOrder>());
Assert.Equal(ActivityStatusCode.Error, activity.Status);
```

The host registers logging and metrics, which Commands' telemetry requires. To
assert on the telemetry, use `Microsoft.Extensions.Diagnostics.Testing`: for
the log lines, add `AddFakeLogging()` and filter by the `CommandTelemetry.Name`
category; for the durations, create a
`MetricCollector<double>` from the host's `IMeterFactory` for
`CommandTelemetry.Name` and `CommandTelemetry.DispatchDuration`. Each host has
its own meter, so tests running in parallel don't see each other's
measurements.

The package depends on `Microsoft.Extensions.Hosting` at runtime.

## Documentation

Full documentation — getting started, every feature, production recommendations, and the design spec — lives in the GitHub repo under [docs/commands/](https://github.com/ArchPillar/extensions/tree/main/docs/commands).

## License

MIT — see the bundled `LICENSE` file.
