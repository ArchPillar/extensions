using System.Collections.Frozen;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.Logging;

namespace ArchPillar.Extensions.Commands.Internal;

// Commands' telemetry for one container, all under CommandTelemetry.Name: the
// activity source, the meter with the dispatch duration histogram, and the
// logger. It decides how a dispatch is recorded on each; the telemetry
// middleware decides when. A singleton, so the container disposes it, and with
// it the activity source it created and the meter. Disposing a meter the
// default IMeterFactory created does nothing (the factory disposes it with the
// container); a custom factory's meter is released here, at the same moment.
internal sealed class CommandInstrumentation : IDisposable
{
    private const string CommandKind = "command";
    private const string BatchKind = "batch";
    private const string ValidationKind = "validation";
    private const string BatchValidationKind = "batch validation";
    private const string LoggedKey = "ArchPillar.Extensions.Commands.Logged";

    private static readonly string? _version = typeof(CommandInstrumentation).Assembly.GetName().Version?.ToString();

    // The ASP.NET Core http.server.request.duration boundaries, so dispatch and
    // request durations line up on a dashboard.
    private static readonly double[] _bucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];

    // Boxed once, so tagging a span or a measurement with a status allocates
    // nothing.
    private static readonly FrozenDictionary<OperationStatus, object> _statusValues = Enum.GetValues<OperationStatus>()
        .Distinct()
        .ToFrozenDictionary(status => status, status => (object)(int)status);

    private readonly ActivitySource _activitySource = new(CommandTelemetry.Name, _version);
    private readonly Meter _meter;
    private readonly Histogram<double> _dispatchDuration;
    private readonly ILogger _logger;

    public CommandInstrumentation(ILoggerFactory loggerFactory, IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(meterFactory);
        _logger = loggerFactory.CreateLogger(CommandTelemetry.Name);
        _meter = meterFactory.Create(CommandTelemetry.Name, _version);
        _dispatchDuration = _meter.CreateHistogram(
            CommandTelemetry.DispatchDuration,
            unit: "s",
            description: "The duration of command dispatches.",
            tags: null,
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = _bucketBoundaries });
    }

    public Activity? StartActivity(CommandContext context)
    {
        Activity? activity = _activitySource.StartActivity(context.OperationName, context.ActivityKind, context.ParentContext);
        if (activity is not null)
        {
            context.EnrichActivity(activity);
        }

        return activity;
    }

    // The timestamp a dispatch's elapsed time is measured from, or 0 when
    // neither the duration metric nor the Debug line will use it: a timestamp
    // per dispatch is a measurable share of the dispatch itself.
    public long StartTimestamp()
    {
        return _dispatchDuration.Enabled || _logger.IsEnabled(LogLevel.Debug) ? Stopwatch.GetTimestamp() : 0;
    }

    // The dispatch ended with a result, as dispatch validation guarantees
    // unless an exception aborted it.
    public void RecordEnded(Activity? activity, CommandContext context, OperationResult result, long startTimestamp)
    {
        if (activity is not null)
        {
            RecordOnSpan(activity, result);
        }

        if (result.Status.IsServerError())
        {
            CommandLog.DispatchFailed(_logger, context.CommandType.FullName, result.Status, FailureDescription(result), NotYetLogged(result.Exception));
        }

        if (startTimestamp == 0)
        {
            return;
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        var commandType = context.CommandType.FullName;
        var kind = DispatchKind(context);
        RecordDuration(elapsed, commandType, kind, new(CommandTelemetry.StatusTag, StatusValue(result.Status)));
        CommandLog.DispatchEnded(_logger, commandType, kind, elapsed.TotalMilliseconds, result.Status);
    }

    // Only the dispatch's own cancellation aborts it: dispatch validation turns
    // every other exception into a result. It is not a failure, so it is not
    // logged as an error; the span records the exception, and the duration
    // and the Debug line name its type where a result would give a status.
    public void RecordAborted(Activity? activity, CommandContext context, Exception exception, long startTimestamp)
    {
        if (activity is not null)
        {
            activity.AddException(exception);
            activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        }

        if (startTimestamp == 0)
        {
            return;
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        var commandType = context.CommandType.FullName;
        var kind = DispatchKind(context);
        var errorType = exception.GetType().FullName;
        RecordDuration(elapsed, commandType, kind, new(CommandTelemetry.ErrorTypeTag, errorType));
        CommandLog.DispatchAborted(_logger, commandType, kind, elapsed.TotalMilliseconds, errorType);
    }

    public void Dispose()
    {
        _activitySource.Dispose();
        _meter.Dispose();
    }

    private static void RecordOnSpan(Activity activity, OperationResult result)
    {
        if (result.IsFailure)
        {
            activity.SetTag(CommandTelemetry.StatusTag, StatusValue(result.Status));
            activity.SetStatus(ActivityStatusCode.Error, FailureDescription(result));
        }

        if (result.Exception is not null)
        {
            activity.AddException(result.Exception);
        }
    }

    // The outcome is the status of a dispatch that ended with a result, or the
    // error type of one an exception aborted.
    private void RecordDuration(TimeSpan elapsed, string? commandType, string kind, KeyValuePair<string, object?> outcome)
    {
        if (!_dispatchDuration.Enabled)
        {
            return;
        }

        var tags = new TagList
        {
            { CommandTelemetry.CommandTypeTag, commandType },
            outcome,
            { CommandTelemetry.DispatchKindTag, kind },
        };
        _dispatchDuration.Record(elapsed.TotalSeconds, tags);
    }

    private static object StatusValue(OperationStatus status)
    {
        return _statusValues.TryGetValue(status, out var value) ? value : (int)status;
    }

    // Only a result built by hand, not by a factory, has no problem detail.
    private static string FailureDescription(OperationResult result)
    {
        return result.Problem?.Detail ?? result.Status.ToString();
    }

    // A nested dispatch's failure reaches the dispatches around it carrying the
    // same exception. The first to log it marks it in Exception.Data, so its
    // stack trace is logged once; the others log their failure without it.
    private static Exception? NotYetLogged(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        if (exception.Data.Contains(LoggedKey))
        {
            return null;
        }

        exception.Data[LoggedKey] = true;
        return exception;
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
