using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Internal;

// The pipeline's terminal handler: runs the dispatch's command, or commands,
// through their registration. Validation runs here, inside the user's
// middlewares (typically a transaction), so validation reads and the handler's
// writes see the same data. A validate-only dispatch ends after validation.
internal sealed class CommandRouter(IServiceProvider services) : IPipelineHandler<CommandContext>
{
    public async Task HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        CommandRegistration registration = context.Registration
            ?? throw new UnreachableException("DispatchValidationMiddleware sets the registration before the router runs.");

        context.Result = context.BatchCommands is { } commands
            ? await SendBatchAsync(registration, commands, context, cancellationToken).ConfigureAwait(false)
            : await SendOneAsync(registration, context.Command!, context, cancellationToken).ConfigureAwait(false);
    }

    // Validation ends the dispatch with its failure, or with Ok when the
    // dispatch only validates; otherwise the handler runs.
    private static bool EndsAfterValidation(CommandContext context, [NotNullWhen(true)] out OperationResult? result)
    {
        result = context.Validation.ToFailureResult();
        if (result is null && context.IsValidateOnly)
        {
            result = OperationResult.Ok();
        }

        return result is not null;
    }

    private async Task<OperationResult> SendOneAsync(
        CommandRegistration registration,
        IDispatchable command,
        CommandContext context,
        CancellationToken cancellationToken)
    {
        ICommandHandler handler = registration.ResolveHandler(services);

        await registration.ValidateAsync(handler, command, context.Validation, cancellationToken).ConfigureAwait(false);
        if (EndsAfterValidation(context, out OperationResult? result))
        {
            return result;
        }

        OperationResult? handled = await registration.HandleAsync(handler, command, cancellationToken).ConfigureAwait(false);
        return handled ?? DispatchFailures.HandlerReturnedNull(
            registration.CommandType, handler.GetType(), nameof(ICommandHandler<>.HandleAsync));
    }

    private Task<OperationResult> SendBatchAsync(
        CommandRegistration registration,
        IReadOnlyList<IDispatchable> commands,
        CommandContext context,
        CancellationToken cancellationToken)
    {
        ICommandHandler? batchHandler = registration.ResolveBatchHandler(services);

        return batchHandler is null
            ? SendItemByItemAsync(registration, commands, context, cancellationToken)
            : SendToBatchHandlerAsync(registration, batchHandler, commands, context, cancellationToken);
    }

    private static async Task<OperationResult> SendToBatchHandlerAsync(
        CommandRegistration registration,
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        CommandContext context,
        CancellationToken cancellationToken)
    {
        await registration.ValidateBatchAsync(batchHandler, commands, context.Validation, cancellationToken).ConfigureAwait(false);
        if (EndsAfterValidation(context, out OperationResult? result))
        {
            return result;
        }

        OperationResult? handled = await registration.HandleBatchAsync(batchHandler, commands, cancellationToken).ConfigureAwait(false);
        return handled ?? DispatchFailures.HandlerReturnedNull(
            registration.CommandType, batchHandler.GetType(), nameof(IBatchCommandHandler<>.HandleBatchAsync));
    }

    // Every item is validated before any is handled, so an invalid item stops
    // the batch before it changes anything.
    private async Task<OperationResult> SendItemByItemAsync(
        CommandRegistration registration,
        IReadOnlyList<IDispatchable> commands,
        CommandContext context,
        CancellationToken cancellationToken)
    {
        ICommandHandler handler = registration.ResolveHandler(services);

        await ValidateItemsAsync(registration, handler, commands, context.Validation, cancellationToken).ConfigureAwait(false);
        if (EndsAfterValidation(context, out OperationResult? result))
        {
            return result;
        }

        return await HandleItemsAsync(registration, handler, commands, cancellationToken).ConfigureAwait(false);
    }

    private static async Task ValidateItemsAsync(
        CommandRegistration registration,
        ICommandHandler handler,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < commands.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var itemValidation = new ItemValidationContext(validation, i);
            await registration.ValidateAsync(handler, commands[i], itemValidation, cancellationToken).ConfigureAwait(false);
        }
    }

    // Stops at the first failure: the items before it stay handled, so the
    // failure carries the failed item's index.
    private static async Task<OperationResult> HandleItemsAsync(
        CommandRegistration registration,
        ICommandHandler handler,
        IReadOnlyList<IDispatchable> commands,
        CancellationToken cancellationToken)
    {
        var results = new OperationResult[commands.Count];
        for (var i = 0; i < commands.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OperationResult result = await registration.HandleAsync(handler, commands[i], cancellationToken).ConfigureAwait(false)
                ?? DispatchFailures.HandlerReturnedNull(registration.CommandType, handler.GetType(), nameof(ICommandHandler<>.HandleAsync));
            if (result.IsFailure)
            {
                return WithItemIndex(result, i);
            }

            results[i] = result;
        }

        return registration.ComposeBatchResult(results);
    }

    private static OperationFailure WithItemIndex(OperationResult failure, int index)
    {
        OperationProblem problem = failure.Problem ?? new OperationProblem
        {
            Type  = failure.Status.Type(),
            Title = failure.Status.Title(),
        };

        Dictionary<string, object?> extensions = problem.Extensions is null ? [] : new(problem.Extensions);
        extensions["index"] = index;

        return new OperationFailure
        {
            Status    = failure.Status,
            Exception = failure.Exception,
            Problem   = new OperationProblem
            {
                Type       = problem.Type,
                Title      = problem.Title,
                Detail     = problem.Detail,
                Instance   = problem.Instance,
                Errors     = problem.Errors,
                Extensions = extensions,
            },
        };
    }
}
