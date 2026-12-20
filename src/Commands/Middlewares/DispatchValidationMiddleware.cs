using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Makes every dispatch end with a result: a command with no registration, an
// exception from a later middleware or the handler, and a dispatch that ends
// without a result each become a failure. It runs before any user middleware,
// so the no-registration failure skips them. An OperationException gives back
// the failure it carries; any other exception, or an OperationException
// carrying a success, is a 500. Cancelling the dispatch propagates; it is not
// an outcome. An OperationCanceledException the dispatch did not ask for (an
// HttpClient timeout, say) is a 500 like any other unhandled exception. (An
// empty batch never gets here: the dispatcher ends it.)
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

        try
        {
            await next(context, cancellationToken);
        }
        catch (OperationException ex)
        {
            context.Result = ex.Result.IsFailure ? ex.Result : OperationResult.Failed(ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            context.Result = OperationResult.Failed(ex);
        }

        context.Result ??= DispatchFailures.ResultMissing(context.CommandType);
    }
}
