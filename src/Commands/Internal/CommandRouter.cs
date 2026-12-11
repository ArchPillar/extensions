using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands.Internal;

// The pipeline's terminal handler: runs the dispatch's command, or commands,
// through their registration. Validation runs here, inside the user's
// middlewares (typically a transaction), so validation reads and the handler's
// writes see the same data.
internal sealed class CommandRouter(CommandRegistry registry, IServiceProvider services) : IPipelineHandler<CommandContext>
{
    public async Task HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!registry.TryGet(context.CommandType, out CommandRegistration? registration))
        {
            throw new InvalidOperationException($"No command handler registered for {context.CommandType.FullName}.");
        }

        context.Result = context.BatchCommands is { } commands
            ? await SendBatchAsync(registration, commands, context.Validation, cancellationToken).ConfigureAwait(false)
            : await SendOneAsync(registration, context.Command!, context.Validation, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> SendOneAsync(
        CommandRegistration registration,
        IDispatchable command,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        ICommandHandler handler = registration.ResolveHandler(services);

        await registration.ValidateAsync(handler, command, validation, cancellationToken).ConfigureAwait(false);
        OperationFailure? failure = validation.ToFailureResult();
        if (failure is not null)
        {
            return failure;
        }

        return await registration.HandleAsync(handler, command, cancellationToken).ConfigureAwait(false);
    }

    private Task<OperationResult> SendBatchAsync(
        CommandRegistration registration,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        ICommandHandler? batchHandler = registration.ResolveBatchHandler(services);

        return batchHandler is null
            ? SendItemByItemAsync(registration, commands, cancellationToken)
            : SendToBatchHandlerAsync(registration, batchHandler, commands, validation, cancellationToken);
    }

    private static async Task<OperationResult> SendToBatchHandlerAsync(
        CommandRegistration registration,
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        await registration.ValidateBatchAsync(batchHandler, commands, validation, cancellationToken).ConfigureAwait(false);
        OperationFailure? failure = validation.ToFailureResult();
        if (failure is not null)
        {
            return failure;
        }

        return await registration.HandleBatchAsync(batchHandler, commands, cancellationToken).ConfigureAwait(false);
    }

    // Each item is validated, then handled, stopping at the first failure.
    private async Task<OperationResult> SendItemByItemAsync(
        CommandRegistration registration,
        IReadOnlyList<IDispatchable> commands,
        CancellationToken cancellationToken)
    {
        ICommandHandler handler = registration.ResolveHandler(services);
        var results = new OperationResult[commands.Count];

        for (var i = 0; i < commands.Count; i++)
        {
            var itemValidation = new ValidationContext();
            await registration.ValidateAsync(handler, commands[i], itemValidation, cancellationToken).ConfigureAwait(false);
            OperationFailure? failure = itemValidation.ToFailureResult();
            if (failure is not null)
            {
                return failure;
            }

            OperationResult result = await registration.HandleAsync(handler, commands[i], cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return result;
            }

            results[i] = result;
        }

        return registration.ComposeBatchResult(results);
    }
}
