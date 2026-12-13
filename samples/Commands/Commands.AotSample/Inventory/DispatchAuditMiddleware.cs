using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Pipelines;

namespace Commands.AotSample.Inventory;

// A user middleware: it runs around validation and the handler of every
// dispatch, after the built-in ones.
internal sealed class DispatchAuditMiddleware(DispatchAudit audit) : IPipelineMiddleware<CommandContext>
{
    public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
    {
        audit.Record(context.CommandType.Name);
        return next(context, cancellationToken);
    }
}
