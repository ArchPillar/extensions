using ArchPillar.Extensions.Pipelines;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Turns exceptions from later middlewares and the handler into results: an
// OperationException gives back the result it carries, any other exception a
// 500. Cancellation propagates; it is not an outcome.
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
            await next(context, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationException ex)
        {
            context.Result = ex.Result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            context.Result = OperationResult.Failed(ex);
        }
    }
}
