# Commands.AspireSample

Runs Commands.WebApiSample under an Aspire AppHost, so ArchPillar.Extensions.Commands' telemetry shows up in the Aspire dashboard.

## What it shows
- Traces: each HTTP request, with its command dispatch as a child span (`Commands.CreateNote` under the ASP.NET Core request), tagged with the status, batch size and validate-only flag.
- Metrics: `archpillar.commands.dispatch.duration`, filterable by `command.type`, `command.status` (`error.type` for a cancelled dispatch) and `command.dispatch.kind`; its count is the throughput.
- Logs: a Debug `Dispatched {CommandType} ({DispatchKind}) in {ElapsedMilliseconds} ms: {Status}` line per dispatch, in the `ArchPillar.Extensions.Commands` category, linked to its trace.

## Running
```bash
dotnet run --project samples/Commands/Commands.AspireSample
```
Starts the WebApi sample and the dashboard; the console prints the dashboard login URL. Send a few requests to the `notes` resource (its URL is on the dashboard's Resources page), for example `POST /notes` with `{"title":"Hello","body":"World"}`, the same with an empty title for a 400, and `POST /notes/batch`. Then open Traces, Metrics (meter `ArchPillar.Extensions.Commands`) and Structured logs.

## Notes
- The dashboard keeps telemetry in memory, so nothing else needs to run, and it is gone when the AppHost stops.
- The WebApi sample wires OpenTelemetry itself (`AddSource` / `AddMeter` with `CommandTelemetry.Name`) and exports over OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which Aspire does. Run on its own, it exports nothing.
- This sample adds the OpenTelemetry and Aspire packages; the Commands library itself depends only on the BCL's `System.Diagnostics` and the logging and metrics abstractions.
