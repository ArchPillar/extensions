using System.Diagnostics;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Starts an Activity on the Commands-owned activity source (CommandTelemetry.Name) for every
// dispatch, so subscribers can listen to command dispatches without also
// receiving every other pipeline's activities. Records failures from the result.
internal sealed class CommandActivityMiddleware : IPipelineMiddleware<CommandContext>
{
    public Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Activity? activity = CommandTelemetry.Instance.StartActivity(
            context.OperationName,
            context.ActivityKind,
            context.ParentContext);

        if (activity is null)
        {
            return next(context, cancellationToken);
        }

        return InvokeWithActivityAsync(activity, context, next, cancellationToken);
    }

    private static async Task InvokeWithActivityAsync(
        Activity activity,
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        using (activity)
        {
            try
            {
                context.EnrichActivity(activity);

                await next(context, cancellationToken);

                // DispatchValidationMiddleware (registered inside this one)
                // absorbs OperationException / unhandled throws into context.Result.
                // From this middleware's perspective the call returned
                // normally — so we have to consult the result slot to know
                // whether the dispatch actually succeeded.
                if (context.Result is { IsFailure: true } failure)
                {
                    activity.SetTag(CommandTelemetry.StatusTag, (int)failure.Status);
                    activity.SetStatus(
                        ActivityStatusCode.Error,
                        failure.Problem?.Detail ?? failure.Status.ToString());
                }
            }
            catch (Exception ex)
            {
                activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
                {
                    { "exception.type", ex.GetType().FullName },
                    { "exception.message", ex.Message },
                    { "exception.stacktrace", ex.StackTrace },
                    { "exception.escaped", true },
                }));
                activity.SetStatus(ActivityStatusCode.Error, ex.Message);
                throw;
            }
        }
    }
}
