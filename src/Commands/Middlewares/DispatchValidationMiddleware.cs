using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Validates the dispatch itself, before any user middleware runs. On the way
// in it ends a dispatch that cannot or need not run: a command with no
// registration (the dispatcher looked it up) is a failure, an empty batch has
// nothing to run (Ok, plain when the dispatch only validates). On the way out
// it fails a dispatch that ended without a result.
internal sealed class DispatchValidationMiddleware(CommandRegistry registry) : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.Registration is not { } registration)
        {
            context.Result = DispatchFailures.HandlerMissing(context.CommandType, registry.FindBatchHandler(context.CommandType));
            return;
        }

        if (context.BatchCommands is { Count: 0 })
        {
            context.Result = context.IsValidateOnly ? OperationResult.Ok() : registration.ComposeBatchResult([]);
            return;
        }

        await next(context, cancellationToken);
        context.Result ??= DispatchFailures.ResultMissing(context.CommandType);
    }
}
