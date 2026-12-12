using System.Diagnostics;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.Logging;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Observes every dispatch under the one name CommandTelemetry.Name: a span on
// the Commands-owned activity source and log lines in that category. It runs
// first, so it sees the result dispatch validation guarantees, and it never
// changes that result. It always awaits the pipeline: running without
// telemetry is a configuration mistake, so there is no unobserved fast path.
internal sealed class CommandTelemetryMiddleware : IPipelineMiddleware<CommandContext>
{
    private const string CommandKind = "command";
    private const string BatchKind = "batch";
    private const string ValidationKind = "validation";
    private const string BatchValidationKind = "batch validation";

    private readonly ILogger _logger;

    public CommandTelemetryMiddleware(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _logger = loggerFactory.CreateLogger(CommandTelemetry.Name);
    }

    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        using Activity? activity = CommandTelemetry.Instance.StartActivity(
            context.OperationName,
            context.ActivityKind,
            context.ParentContext);
        if (activity is not null)
        {
            context.EnrichActivity(activity);
        }

        // Only the Debug line needs the elapsed time; a timestamp per dispatch
        // is a measurable share of the dispatch itself.
        var start = _logger.IsEnabled(LogLevel.Debug) ? Stopwatch.GetTimestamp() : 0;

        try
        {
            await next(context, cancellationToken);
        }
        catch (Exception ex)
        {
            // Only the dispatch's own cancellation gets here: dispatch
            // validation turns every other exception into a result. It is not
            // an outcome, so it is recorded on the span and not logged.
            activity?.AddException(ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }

        OperationResult result = context.Result!;
        if (activity is not null)
        {
            RecordOnSpan(activity, result);
        }

        if (result.Status.IsServerError())
        {
            CommandLog.DispatchFailed(_logger, context.CommandType.FullName, result.Status, result.Problem?.Detail, result.Exception);
        }

        if (start != 0)
        {
            CommandLog.DispatchEnded(_logger, context.CommandType.FullName, DispatchKind(context), Stopwatch.GetElapsedTime(start).TotalMilliseconds, result.Status);
        }
    }

    private static void RecordOnSpan(Activity activity, OperationResult result)
    {
        if (result.IsFailure)
        {
            activity.SetTag(CommandTelemetry.StatusTag, (int)result.Status);
            activity.SetStatus(ActivityStatusCode.Error, result.Problem?.Detail ?? result.Status.ToString());
        }

        if (result.Exception is not null)
        {
            activity.AddException(result.Exception);
        }
    }

    private static string DispatchKind(CommandContext context)
    {
        return (context.IsBatch, context.IsValidateOnly) switch
        {
            (false, false) => CommandKind,
            (true, false) => BatchKind,
            (false, true) => ValidationKind,
            (true, true) => BatchValidationKind,
        };
    }
}
