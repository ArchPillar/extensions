using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Validates the dispatch itself, before any user middleware runs. On the way
// in it finds the command's registration, or ends the dispatch: a missing
// handler is a failure, an empty batch has nothing to run (Ok, plain when the
// dispatch only validates). Attaching the registration makes
// CommandContext.Result reject a success of the wrong type where it is set.
// On the way out it fails a dispatch that ended without a result.
internal sealed class DispatchValidationMiddleware(CommandRegistry registry) : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (!registry.TryGet(context.CommandType, out CommandRegistration? registration))
        {
            context.Result = DispatchFailures.HandlerMissing(context.CommandType, registry.FindBatchHandler(context.CommandType));
            return;
        }

        if (context.BatchCommands is { Count: 0 })
        {
            context.Result = context.IsValidateOnly ? OperationResult.Ok() : registration.ComposeBatchResult([]);
            return;
        }

        context.Registration = registration;
        await next(context, cancellationToken).ConfigureAwait(false);
        context.Result ??= DispatchFailures.ResultMissing(context.CommandType);
    }
}
