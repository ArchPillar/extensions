using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Commands.AotSample.Checks;
using Commands.AotSample.Inventory;
using Commands.AotSample.Inventory.Commands;
using Commands.AotSample.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// ---------------------------------------------------------------------------
// Commands.AotSample
//
// Proves ArchPillar.Extensions.Commands works in a NativeAOT app. Published as a
// native binary in CI, it runs every AOT-sensitive path and checks the outcome:
//   - typed, runtime-typed and nested dispatch; a command with no handler
//   - validation and validate-only, for one command and for a batch
//   - batches with and without a batch handler, with value- and reference-type
//     results, typed and runtime-typed
//   - a custom middleware, an exception becoming a 500, cancellation
//   - registration checks: an ambiguous command type, startup validation
//   - telemetry: the span, the duration measurement and the log lines
// Each check prints OK or BROKEN; the exit code is 0 only when all pass.
//
// The commands live under Inventory/, the check runner under Checks/ and the
// in-process telemetry observers under Telemetry/, one file per class.
// ---------------------------------------------------------------------------

using var telemetry = new TelemetryRecorder();
using var logs = new LogRecorder();

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddProvider(logs);
builder.Logging.AddFilter(CommandTelemetry.Name, LogLevel.Debug);

builder.Services.AddSingleton<InMemoryItemStore>();
builder.Services.AddSingleton<DispatchAudit>();
builder.Services.AddCommands();
builder.Services.AddCommandHandler<AddItem, Guid, AddItemHandler>();
builder.Services.AddBatchCommandHandler<AddItem, Guid, AddItemBatchHandler>();
builder.Services.AddCommandHandler<RemoveItem, RemoveItemHandler>();
builder.Services.AddCommandHandler<ImportItem, ItemReference, ImportItemHandler>();
builder.Services.AddCommandHandler<CountStock, CountStockHandler>();
builder.Services.AddPipelineMiddleware<CommandContext, DispatchAuditMiddleware>();

using IHost host = builder.Build();
InMemoryItemStore store = host.Services.GetRequiredService<InMemoryItemStore>();
DispatchAudit audit = host.Services.GetRequiredService<DispatchAudit>();
var checks = new CheckRunner(host.Services);

// Dispatch

await checks.RunAsync("typed dispatch", async dispatcher =>
{
    OperationResult<Guid> result = await dispatcher.SendAsync(new AddItem("bolts", 5));
    Expect.Status(OperationStatus.Created, result);
    Expect.That(store.Find(result.Value) is not null, "the store to hold the new item");
});

await checks.RunAsync("no-result dispatch", async dispatcher =>
{
    var id = store.Create("nuts", 3);
    OperationResult result = await dispatcher.SendAsync(new RemoveItem(id));
    Expect.Status(OperationStatus.NoContent, result);
    Expect.That(store.Find(id) is null, "the item to be removed");
});

await checks.RunAsync("runtime-typed dispatch", async dispatcher =>
{
    IDispatchable command = new AddItem("bolts", 5);
    OperationResult result = await dispatcher.SendAsync(command);
    Expect.Status(OperationStatus.Created, result);
    Expect.That(result is OperationResult<Guid> { Value: var id } && id != Guid.Empty, "the handler's typed result");
});

await checks.RunAsync("operation exception gives back its failure", async dispatcher =>
{
    OperationResult result = await dispatcher.SendAsync(new RemoveItem(Guid.NewGuid()));
    Expect.Status(OperationStatus.NotFound, result);
});

await checks.RunAsync("nested dispatch", async dispatcher =>
{
    OperationResult<ItemReference> result = await dispatcher.SendAsync(new ImportItem("washers"));
    Expect.Status(OperationStatus.Created, result);
    Expect.That(result.Value is { } item && store.Find(item.Id)?.Name == "washers", "the imported item in the store");
});

await checks.RunAsync("missing handler", async dispatcher =>
{
    OperationResult result = await dispatcher.SendAsync(new ArchiveItem(Guid.NewGuid()));
    Expect.Status(OperationStatus.InternalServerError, result);
    Expect.That(result.Problem?.Type == "command_handler_missing", "problem type command_handler_missing");
});

// Validation

await checks.RunAsync("validation failure", async dispatcher =>
{
    OperationResult<Guid> result = await dispatcher.SendAsync(new AddItem("", 0));
    Expect.Status(OperationStatus.BadRequest, result);
    Expect.That(result.Problem?.Type == "validation", "problem type validation");
    Expect.Error(result, "command.Name", "required");
    Expect.Error(result, "command.Quantity", "out_of_range");
});

await checks.RunAsync("validate only", async dispatcher =>
{
    var before = store.Count;
    Expect.Status(OperationStatus.Ok, await dispatcher.ValidateAsync(new AddItem("nuts", 3)));
    Expect.Status(OperationStatus.BadRequest, await dispatcher.ValidateAsync(new AddItem("", 0)));
    Expect.That(store.Count == before, "no item added");
});

// Batches

await checks.RunAsync("batch with a batch handler", async dispatcher =>
{
    OperationResult<IReadOnlyList<Guid>> result = await dispatcher.SendBatchAsync<AddItem, Guid>([new("a", 1), new("b", 2), new("c", 3)]);
    Expect.Status(OperationStatus.Ok, result);
    Expect.That(result.Value?.Count == 3, "three ids");
});

await checks.RunAsync("batch item by item", async dispatcher =>
{
    Guid[] ids = [store.Create("a", 1), store.Create("b", 1)];
    OperationResult result = await dispatcher.SendBatchAsync<RemoveItem>([new(ids[0]), new(ids[1])]);
    Expect.Status(OperationStatus.NoContent, result);
    Expect.That(ids.All(id => store.Find(id) is null), "both items removed");
});

await checks.RunAsync("batch item by item with results", async dispatcher =>
{
    OperationResult<IReadOnlyList<ItemReference>> result = await dispatcher.SendBatchAsync<ImportItem, ItemReference>([new("gears"), new("springs")]);
    Expect.Status(OperationStatus.Created, result);
    string[] expected = ["gears", "springs"];
    Expect.That(result.Value?.Select(item => item.Name).SequenceEqual(expected) == true, "the names in input order");
});

await checks.RunAsync("runtime-typed batch", async dispatcher =>
{
    var before = store.Count;
    OperationResult result = await dispatcher.SendBatchAsync<IDispatchable>([new AddItem("a", 1), new AddItem("b", 1)]);
    Expect.That(result.IsSuccess, $"success, got {result.Status}");
    Expect.That(store.Count == before + 2, "two items added");
});

await checks.RunAsync("batch validation by the batch handler", async dispatcher =>
{
    OperationResult result = await dispatcher.ValidateBatchAsync<AddItem>([new("a", 1), new("", 1)]);
    Expect.Status(OperationStatus.BadRequest, result);
    Expect.Error(result, "commands[1].Name", "required");
});

await checks.RunAsync("batch validation item by item", async dispatcher =>
{
    OperationResult result = await dispatcher.ValidateBatchAsync<ImportItem>([new("gears"), new("")]);
    Expect.Status(OperationStatus.BadRequest, result);
    Expect.Error(result, "[1].command.Name", "required");
});

// The pipeline

await checks.RunAsync("custom middleware", async dispatcher =>
{
    var before = audit.Entries.Count;
    await dispatcher.SendAsync(new RemoveItem(store.Create("a", 1)));
    string[] expected = [nameof(RemoveItem)];
    Expect.That(audit.Entries.Skip(before).SequenceEqual(expected), "one audit entry, RemoveItem");
});

await checks.RunAsync("exception becomes a 500", async dispatcher =>
{
    OperationResult result = await dispatcher.SendAsync(new CountStock());
    Expect.Status(OperationStatus.InternalServerError, result);
    Expect.That(result.Exception is InvalidOperationException, "the handler's InvalidOperationException on the result");
});

await checks.RunAsync("cancellation propagates", async dispatcher =>
{
    await Expect.ThrowsAsync<OperationCanceledException>(
        () => dispatcher.SendAsync(new AddItem("bolts", 5), new CancellationToken(canceled: true)));
});

// Registration

await checks.RunAsync("ambiguous command is rejected", _ =>
{
    var services = new ServiceCollection();
    InvalidOperationException exception = Expect.Throws<InvalidOperationException>(
        () => services.AddCommandHandler<AmbiguousCommand, AmbiguousCommandHandler>());
    Expect.That(exception.Message.Contains("ICommand and ICommand<"), $"both command interfaces named, got: {exception.Message}");
    return Task.CompletedTask;
});

await checks.RunAsync("startup validation", _ =>
{
    host.Services.ValidateCommandRegistrations();
    return Task.CompletedTask;
});

// Telemetry: each check looks only at what its own dispatches recorded.

await checks.RunAsync("telemetry: span", async dispatcher =>
{
    var before = telemetry.Spans.Count;
    await dispatcher.SendAsync(new AddItem("bolts", 5));
    Expect.That(
        telemetry.Spans.Skip(before).Any(span => Equals(span.GetTagItem(CommandTelemetry.CommandTypeTag), typeof(AddItem).FullName)),
        "a span tagged with AddItem");
});

await checks.RunAsync("telemetry: duration", async dispatcher =>
{
    var before = telemetry.Durations.Count;
    await dispatcher.SendAsync(new AddItem("bolts", 5));
    Expect.That(
        telemetry.Durations.Skip(before).Any(duration =>
            Equals(duration.Tags.GetValueOrDefault(CommandTelemetry.CommandTypeTag), typeof(AddItem).FullName)
            && Equals(duration.Tags.GetValueOrDefault(CommandTelemetry.StatusTag), (int)OperationStatus.Created)
            && Equals(duration.Tags.GetValueOrDefault(CommandTelemetry.DispatchKindTag), "command")),
        "a measurement for AddItem tagged 201 and command");
});

await checks.RunAsync("telemetry: logs", async dispatcher =>
{
    var before = logs.Logs.Count;
    await dispatcher.SendAsync(new AddItem("bolts", 5));
    await dispatcher.SendAsync(new CountStock());
    RecordedLog[] lines = [.. logs.Logs.Skip(before).Where(log => log.Category == CommandTelemetry.Name)];
    Expect.That(
        lines.Any(log => log.Id.Id == 1 && log.Level == LogLevel.Debug && log.Message.Contains(nameof(AddItem))),
        "event 1 at Debug naming AddItem");
    Expect.That(
        lines.Any(log => log.Id.Id == 2 && log.Level == LogLevel.Error && log.Message.Contains(nameof(CountStock))),
        "event 2 at Error naming CountStock");
});

await checks.RunAsync("telemetry: cancellation", async dispatcher =>
{
    var durationsBefore = telemetry.Durations.Count;
    var logsBefore = logs.Logs.Count;
    await Expect.ThrowsAsync<OperationCanceledException>(
        () => dispatcher.SendAsync(new AddItem("bolts", 5), new CancellationToken(canceled: true)));
    Expect.That(
        telemetry.Durations.Skip(durationsBefore).Any(duration =>
            Equals(duration.Tags.GetValueOrDefault(CommandTelemetry.CommandTypeTag), typeof(AddItem).FullName)
            && duration.Tags.ContainsKey(CommandTelemetry.ErrorTypeTag)
            && !duration.Tags.ContainsKey(CommandTelemetry.StatusTag)),
        "a measurement for AddItem with error.type and no status");
    Expect.That(
        logs.Logs.Skip(logsBefore).Any(log => log.Id.Id == 3 && log.Level == LogLevel.Debug && log.Message.Contains(nameof(AddItem))),
        "event 3 at Debug naming AddItem");
});

return checks.Summarize();
