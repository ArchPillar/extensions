using System.Diagnostics;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Records every dispatch through the container's CommandInstrumentation: a
// span, a duration and log lines. It runs first, so it sees the result
// dispatch validation guarantees, and it never changes that result. A dispatch
// ends one of two ways, each recorded: with that result, or aborted by its own
// cancellation, the one exception dispatch validation lets through (no
// finally: an aborted dispatch has no result). It always awaits the pipeline:
// running without telemetry is a configuration mistake, so there is no
// unobserved fast path.
internal sealed class CommandTelemetryMiddleware(CommandInstrumentation instrumentation) : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        using Activity? activity = instrumentation.StartActivity(context);
        var startTimestamp = instrumentation.StartTimestamp();
        try
        {
            await next(context, cancellationToken);
        }
        catch (Exception ex)
        {
            instrumentation.RecordAborted(activity, context, ex, startTimestamp);
            throw;
        }

        instrumentation.RecordEnded(activity, context, context.Result!, startTimestamp);
    }
}
