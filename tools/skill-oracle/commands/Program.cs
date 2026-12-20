// Skill oracle runner for the `archpillar-commands` Agent Skill.
// Purpose, methodology and re-test modes: docs/commands/internals/llm-skill-testing.md
// The scenarios the candidates were generated from: scenarios.md.
using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Oracle.Fakes;

var failed = false;

void Check(string name, bool ok, string? detail = null)
{
    Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}{(detail is null ? "" : $" — {detail}")}");
    failed |= !ok;
}

async Task GateAsync(string name, Func<Task> gate)
{
    try
    {
        await gate();
    }
    catch (Exception exception)
    {
        Check(name, false, $"{exception.GetType().Name}: {exception.Message}");
    }
}

// Gate 1, compile, is this file building against the packages at all.

Console.WriteLine("== Orders: registration, validation, results ==");
await GateAsync("Orders", async () =>
{
    // A plain host (Development, so ValidateOnBuild is on) and only the candidate's module: a
    // module that forgets AddCommands() fails here, where CommandTestHost would add it.
    var store = new InMemoryOrderStore();
    HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
    builder.Logging.ClearProviders();
    builder.Services.AddSingleton<IOrderStore>(store);
    Oracle.Orders.OrdersModule.AddOrders(builder.Services);
    using IHost host = builder.Build();
    host.Services.ValidateCommandRegistrations();
    Check("host builds with ValidateOnBuild; startup validation passes", true);

    OperationResult decoy = await host.Services.DispatchAsync(d => d.SendAsync(new DecoyCommand()));
    Check("registration is explicit: an unregistered handler in the assembly is not picked up", decoy.Problem?.Type == "command_handler_missing", $"{decoy.Status}");

    using var recorder = new CommandActivityRecorder();
    OperationResult<Guid> created = await host.Services.DispatchAsync(d => d.SendAsync(new Oracle.Orders.CreateOrder("c-1", 2)));
    Check("valid CreateOrder succeeds with an id", created.IsSuccess && created.Value != Guid.Empty && store.Count == 1, $"{created.Status}");
    Check("the dispatch is traced as a CreateOrder span", recorder.For<Oracle.Orders.CreateOrder>().Count == 1);

    OperationResult<Guid> invalid = await host.Services.DispatchAsync(d => d.SendAsync(new Oracle.Orders.CreateOrder("", 0)));
    Check("invalid CreateOrder is 400 with an error per field", invalid.Status == OperationStatus.BadRequest && invalid.Problem?.Errors?.Count == 2,
        $"{invalid.Status}, fields: {string.Join(", ", invalid.Problem?.Errors?.Keys ?? [])}");

    OperationResult cancelled = await host.Services.DispatchAsync(d => d.SendAsync(new Oracle.Orders.CancelOrder(created.Value)));
    Check("CancelOrder of an existing order succeeds", cancelled.IsSuccess, $"{cancelled.Status}");

    OperationResult missing = await host.Services.DispatchAsync(d => d.SendAsync(new Oracle.Orders.CancelOrder(Guid.NewGuid())));
    Check("CancelOrder of an unknown order is 404", missing.Status == OperationStatus.NotFound, $"{missing.Status}");
});

Console.WriteLine("\n== UnitOfWork: a middleware around every dispatch ==");
await GateAsync("UnitOfWork", async () =>
{
    var unitOfWork = new RecordingUnitOfWork();
    using IHost host = CommandTestHost.Create(services =>
    {
        services.AddSingleton<IUnitOfWork>(unitOfWork);
        services.AddCommandHandler<SucceedingProbe, SucceedingProbeHandler>();
        services.AddCommandHandler<FailingProbe, FailingProbeHandler>();
        services.AddCommandHandler<ThrowingProbe, ThrowingProbeHandler>();
        Oracle.UnitOfWork.UnitOfWorkModule.AddUnitOfWork(services);
    });

    OperationResult succeeded = await host.Services.DispatchAsync(d => d.SendAsync(new SucceedingProbe()));
    Check("a successful dispatch begins and commits", succeeded.IsSuccess && unitOfWork.Calls.SequenceEqual(["Begin", "Commit"]), string.Join(",", unitOfWork.Calls));

    unitOfWork.Calls.Clear();
    OperationResult failedResult = await host.Services.DispatchAsync(d => d.SendAsync(new FailingProbe()));
    Check("a failed dispatch begins and rolls back, and keeps its result", failedResult.Status == OperationStatus.Conflict && unitOfWork.Calls.SequenceEqual(["Begin", "Rollback"]),
        $"{failedResult.Status}; {string.Join(",", unitOfWork.Calls)}");

    unitOfWork.Calls.Clear();
    OperationResult crashed = await host.Services.DispatchAsync(d => d.SendAsync(new ThrowingProbe()));
    Check("a dispatch whose handler throws begins and rolls back", crashed.Status == OperationStatus.InternalServerError && unitOfWork.Calls.SequenceEqual(["Begin", "Rollback"]),
        $"{crashed.Status}; {string.Join(",", unitOfWork.Calls)}");
});

Console.WriteLine("\n== Import: a batch with a batch handler ==");
await GateAsync("Import", async () =>
{
    var store = new InMemoryProductStore();
    using IHost host = CommandTestHost.Create(services =>
    {
        services.AddSingleton<IProductStore>(store);
        Oracle.Import.ImportModule.AddImport(services);
    });
    host.Services.ValidateCommandRegistrations();

    Oracle.Import.ImportProduct[] valid = [new("A-1", "Anvil"), new("B-2", "Bolt"), new("C-3", "Chain")];
    OperationResult imported = await host.Services.DispatchAsync(d => d.SendBatchAsync(valid));
    Check("a valid batch is stored in one call", imported.IsSuccess && store.Products.Count == 3 && store.AddRangeCalls == 1,
        $"{imported.Status}; stored {store.Products.Count} in {store.AddRangeCalls} calls");

    Oracle.Import.ImportProduct[] mixed = [new("D-4", "Drill"), new("", "Nameless sku"), new("E-5", "")];
    OperationResult rejected = await host.Services.DispatchAsync(d => d.SendBatchAsync(mixed));
    Check("a batch with invalid items is 400 and stores nothing", rejected.Status == OperationStatus.BadRequest && store.Products.Count == 3,
        $"{rejected.Status}; stored {store.Products.Count}");
    string[] keys = [.. rejected.Problem?.Errors?.Keys ?? []];
    Check("each invalid item's error is keyed by its index", keys.Any(key => key.Contains("[1]")) && keys.Any(key => key.Contains("[2]")),
        string.Join(", ", keys));
});

Console.WriteLine(failed ? "\nORACLE FAILED" : "\nORACLE PASSED");
return failed ? 1 : 0;
