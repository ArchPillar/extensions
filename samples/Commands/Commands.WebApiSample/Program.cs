using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Pipelines;
using Commands.WebApiSample.Infrastructure;
using Commands.WebApiSample.Notes;
using Commands.WebApiSample.Notes.Commands;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

// ---------------------------------------------------------------------------
// Commands.WebApiSample
//
// A small ASP.NET Core Minimal API showcasing the recommended way to use
// ArchPillar.Extensions.Commands behind HTTP endpoints:
//
//   - Endpoints depend on ICommandDispatcher and forward the bound command.
//   - Reads bypass the dispatcher (EF Core projections directly).
//   - A user-supplied TransactionMiddleware wraps every dispatch.
//   - Failures are mapped to RFC 7807 problem responses via OperationResult.
//   - Telemetry: every dispatch is a span, a duration measurement and log
//     lines under CommandTelemetry.Name, exported over OTLP when an endpoint
//     is configured (run Commands.AspireSample to see them in the dashboard).
//
// The store is a SQLite in-memory database so transactions are real
// (commits/rollbacks observable), without bringing in a server.
// ---------------------------------------------------------------------------

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);

// EF Core — keep the connection open for the app lifetime so the in-memory
// SQLite database survives across requests. The container disposes the
// singleton on shutdown.
builder.Services.AddSingleton<Microsoft.Data.Sqlite.SqliteConnection>(_ =>
{
    var connection = new Microsoft.Data.Sqlite.SqliteConnection("Filename=:memory:");
    connection.Open();
    return connection;
});
builder.Services.AddDbContext<NotesDbContext>((services, options) =>
    options.UseSqlite(services.GetRequiredService<Microsoft.Data.Sqlite.SqliteConnection>()));

// Commands — register the dispatcher, then handlers, then user middlewares.
builder.Services.AddCommands();
builder.Services.AddCommandHandler<CreateNote, Guid, CreateNoteHandler>();
builder.Services.AddCommandHandler<UpdateNote, UpdateNoteHandler>();
builder.Services.AddCommandHandler<ArchiveNote, ArchiveNoteHandler>();
builder.Services.AddCommandHandler<CopyNote, Guid, CopyNoteHandler>();
builder.Services.AddBatchCommandHandler<CreateNote, Guid, CreateNoteBatchHandler>();
builder.Services.AddPipelineMiddleware<CommandContext, TransactionMiddleware>();

// Telemetry — OpenTelemetry subscribes to Commands' one name, and to ASP.NET
// Core's, so each HTTP request is the parent of its command's span. The Debug
// level shows Commands' per-dispatch log line on the console too.
builder.Logging.AddFilter(CommandTelemetry.Name, LogLevel.Debug);
OpenTelemetryBuilder telemetry = builder.Services.AddOpenTelemetry()
    .WithLogging()
    .WithTracing(tracing => tracing
        .AddSource(CommandTelemetry.Name)
        .AddSource("Microsoft.AspNetCore"))
    .WithMetrics(metrics => metrics
        .AddMeter(CommandTelemetry.Name)
        .AddMeter("Microsoft.AspNetCore.Hosting"));
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    telemetry.UseOtlpExporter();
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi();

WebApplication app = builder.Build();


using (IServiceScope scope = app.Services.CreateScope())
{
    NotesDbContext context = scope.ServiceProvider.GetRequiredService<NotesDbContext>();
    await context.Database.EnsureCreatedAsync();
}

// Catch missing handler registrations at startup rather than at first dispatch.
app.Services.ValidateCommandRegistrations();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapNotes();

app.MapGet("/", () => Results.Redirect("/notes"));

await app.RunAsync();
