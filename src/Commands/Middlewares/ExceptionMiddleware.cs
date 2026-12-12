using ArchPillar.Extensions.Pipelines;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Turns exceptions from later middlewares and the handler into results: an
// OperationException gives back the failure it carries, any other exception,
// or an OperationException carrying a success, a 500. Cancelling the dispatch
// propagates; it is not an outcome. An OperationCanceledException the
// dispatch did not ask for (an HttpClient timeout, say) is a 500 like any
// other unhandled exception.
internal sealed class ExceptionMiddleware : IPipelineMiddleware<CommandContext>
{
    public async Task InvokeAsync(
        CommandContext context,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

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
    }
}
