// ---------------------------------------------------------------------------
// Commands.AspireSample
//
// An Aspire AppHost that runs Commands.WebApiSample beside the Aspire
// dashboard, to show ArchPillar.Extensions.Commands' telemetry end to end:
//
//   - Traces: each HTTP request, with its command dispatch as a child span.
//   - Metrics: archpillar.commands.dispatch.duration, by command type, status
//     and dispatch kind; its count is the throughput.
//   - Logs: a Debug line per dispatch, in the ArchPillar.Extensions.Commands
//     category.
//
// The dashboard keeps the telemetry in memory; nothing else needs to run.
// ---------------------------------------------------------------------------

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

// The path is relative to this project. The WebApi sample has no launch
// profile, so its HTTP endpoint is declared here and Aspire picks the port.
builder.AddDotnetProject("notes", "../Commands.WebApiSample/Commands.WebApiSample.csproj")
    .WithHttpEndpoint();

await builder.Build().RunAsync();
