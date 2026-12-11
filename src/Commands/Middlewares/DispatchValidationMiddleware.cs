using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Middlewares;

// Validates the dispatch itself, before any user middleware runs. On the way
// in it finds the command's registration, or ends the dispatch: a missing
// handler is a failure, an empty batch has nothing to run. On the way out it
// checks the dispatch produced a result of the registration's type.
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
            context.Result = registration.ComposeBatchResult([]);
            return;
        }

        context.Registration = registration;
        await next(context, cancellationToken).ConfigureAwait(false);
        context.Result = CheckResult(context, registration);
    }

    // A throw skips this check; the exception middleware outside this one only
    // ever writes failures, and a failure of any shape is a valid result.
    private static OperationResult CheckResult(CommandContext context, CommandRegistration registration)
    {
        if (context.Result is not { } result)
        {
            return DispatchFailures.ResultMissing(context.CommandType);
        }

        if (registration.IsExpectedResult(result, context.IsBatch))
        {
            return result;
        }

        return DispatchFailures.ResultTypeMismatch(
            context.CommandType,
            registration.ExpectedResultType(context.IsBatch),
            result.GetType());
    }
}
