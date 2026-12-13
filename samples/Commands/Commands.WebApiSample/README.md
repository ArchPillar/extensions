# Commands.WebApiSample

Demonstrates ArchPillar.Extensions.Commands behind HTTP endpoints in an ASP.NET Core Minimal API.

## What it shows
- Endpoints depend on `ICommandDispatcher` and forward the bound command.
- Reads bypass the dispatcher — EF Core projections run directly.
- A user-supplied `TransactionMiddleware` wraps every dispatch; a nested dispatch gets a savepoint inside the outer transaction.
- Nested dispatch — `CopyNote`'s handler dispatches `CreateNote`, so the copy goes through `CreateNote`'s validation and runs in a savepoint.
- Failures map to RFC 7807 problem responses via `OperationResult`.
- Atomic batch create — either all notes succeed or the whole batch is rejected with one problem response.
- Telemetry: every dispatch is a span, a duration measurement and log lines under `CommandTelemetry.Name`, wired through OpenTelemetry and exported over OTLP when an endpoint is configured.

## Running
```bash
dotnet run --project samples/Commands/Commands.WebApiSample
```
Starts a web server; `/` redirects to `/notes`. Hit `GET /notes` to list, `POST /notes` to create, `POST /notes/validate` to run the same checks without creating anything (204 or the problem), `PUT /notes/{id}`, `POST /notes/{id}/archive`, `POST /notes/{id}/copy`, and `POST /notes/batch`. In Development the OpenAPI document is served at `/openapi/v1.json`.

## Notes
- The store is a SQLite in-memory database kept open for the app lifetime, so transactions are real (commits and rollbacks observable) and reset each run.
- Run on its own, the sample exports no telemetry: OTLP export turns on only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Run [Commands.AspireSample](../Commands.AspireSample/) to see the spans, metrics and logs in the Aspire dashboard.
