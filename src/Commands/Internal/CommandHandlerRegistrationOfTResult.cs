using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Internal;

// The registration of a command that produces a TResult.
internal sealed class CommandHandlerRegistration<TCommand, TResult>() : CommandRegistration(typeof(TCommand))
    where TCommand : class, ICommand<TResult>
{
    public override ICommandHandler ResolveHandler(IServiceProvider services)
    {
        return services.GetRequiredService<ICommandHandler<TCommand, TResult>>();
    }

    public override ICommandHandler? ResolveBatchHandler(IServiceProvider services)
    {
        return services.GetService<IBatchCommandHandler<TCommand, TResult>>();
    }

    public override Task ValidateAsync(
        ICommandHandler handler,
        IDispatchable command,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        return ((ICommandHandler<TCommand, TResult>)handler).ValidateAsync((TCommand)command, validation, cancellationToken);
    }

    public override async Task<OperationResult> HandleAsync(
        ICommandHandler handler,
        IDispatchable command,
        CancellationToken cancellationToken)
    {
        return await ((ICommandHandler<TCommand, TResult>)handler)
            .HandleAsync((TCommand)command, cancellationToken)
            .ConfigureAwait(false);
    }

    public override Task ValidateBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        return ((IBatchCommandHandler<TCommand, TResult>)batchHandler).ValidateAsync(
            (IReadOnlyList<TCommand>)commands,
            validation,
            cancellationToken);
    }

    public override async Task<OperationResult> HandleBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        CancellationToken cancellationToken)
    {
        return await ((IBatchCommandHandler<TCommand, TResult>)batchHandler)
            .HandleBatchAsync((IReadOnlyList<TCommand>)commands, cancellationToken)
            .ConfigureAwait(false);
    }

    // Every item succeeded through this registration's handler, so each is an
    // OperationResult<TResult>.
    public override OperationResult ComposeBatchResult(IReadOnlyList<OperationResult> itemResults)
    {
        var values = new TResult[itemResults.Count];
        for (var i = 0; i < itemResults.Count; i++)
        {
            values[i] = ((OperationResult<TResult>)itemResults[i]).Value!;
        }

        return new OperationResult<IReadOnlyList<TResult>>
        {
            Status = SharedStatus(itemResults),
            Value = values,
        };
    }

    public override Type ExpectedResultType(bool isBatch)
    {
        return isBatch ? typeof(OperationResult<IReadOnlyList<TResult>>) : typeof(OperationResult<TResult>);
    }
}
