using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Internal;

// The registration of a command that produces no value.
internal sealed class CommandHandlerRegistration<TCommand>() : CommandRegistration(typeof(TCommand))
    where TCommand : class, ICommand
{
    public override ICommandHandler ResolveHandler(IServiceProvider services)
    {
        return services.GetRequiredService<ICommandHandler<TCommand>>();
    }

    public override ICommandHandler? ResolveBatchHandler(IServiceProvider services)
    {
        return services.GetService<IBatchCommandHandler<TCommand>>();
    }

    public override Task ValidateAsync(
        ICommandHandler handler,
        IDispatchable command,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        return ((ICommandHandler<TCommand>)handler).ValidateAsync((TCommand)command, validation, cancellationToken);
    }

    public override ValueTask<OperationResult> HandleAsync(
        ICommandHandler handler,
        IDispatchable command,
        CancellationToken cancellationToken)
    {
        return new(((ICommandHandler<TCommand>)handler).HandleAsync((TCommand)command, cancellationToken));
    }

    public override Task ValidateBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken)
    {
        return ((IBatchCommandHandler<TCommand>)batchHandler).ValidateAsync(
            new TypedBatch<TCommand>(commands),
            validation,
            cancellationToken);
    }

    public override ValueTask<OperationResult> HandleBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        CancellationToken cancellationToken)
    {
        return new(((IBatchCommandHandler<TCommand>)batchHandler).HandleBatchAsync(
            new TypedBatch<TCommand>(commands),
            cancellationToken));
    }

    public override OperationResult ComposeBatchResult(IReadOnlyList<OperationResult> itemResults)
    {
        return new OperationResult { Status = SharedStatus(itemResults) };
    }

    public override Type ExpectedResultType(bool isBatch)
    {
        return typeof(OperationResult);
    }
}
