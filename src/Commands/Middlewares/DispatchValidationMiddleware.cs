using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Validates the dispatch itself, before any user middleware runs. On the way
// in it ends a dispatch that cannot run: a command with no registration (the
// dispatcher looked it up) is a failure. On the way out it fails a dispatch
// that ended without a result. (An empty batch never gets here: the dispatcher
// ends it.)
internal sealed class DispatchValidationMiddleware(CommandRegistry registry) : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.Registration is null)
        {
            context.Result = DispatchFailures.HandlerMissing(context.CommandType, registry.FindBatchHandler(context.CommandType));
            return;
        }

        await next(context, cancellationToken);
        context.Result ??= DispatchFailures.ResultMissing(context.CommandType);
    }
}
