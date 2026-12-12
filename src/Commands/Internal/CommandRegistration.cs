using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Internal;

// What a dispatch needs to know about one command type: how to resolve its
// handlers, how to call them with the command's real type, and the result type
// a dispatch of it must end with. One per AddCommandHandler call; the router
// owns the flow, a registration owns the casts.
internal abstract class CommandRegistration(Type commandType)
{
    public Type CommandType { get; } = commandType;

    // The span name, built once per command type rather than per dispatch.
    public string OperationName { get; } = OperationNameOf(commandType);

    public static string OperationNameOf(Type commandType)
    {
        return "Commands." + commandType.Name;
    }

    public abstract ICommandHandler ResolveHandler(IServiceProvider services);

    public abstract ICommandHandler? ResolveBatchHandler(IServiceProvider services);

    public abstract Task ValidateAsync(
        ICommandHandler handler,
        IDispatchable command,
        IValidationContext validation,
        CancellationToken cancellationToken);

    // ValueTask, here and on the router's batch path: when the handler
    // completes synchronously, passing its result on allocates no task. Each
    // is awaited once, at once. The router writes a single command's result
    // to the context itself.
    public abstract ValueTask<OperationResult> HandleAsync(
        ICommandHandler handler,
        IDispatchable command,
        CancellationToken cancellationToken);

    public abstract Task ValidateBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        IValidationContext validation,
        CancellationToken cancellationToken);

    public abstract ValueTask<OperationResult> HandleBatchAsync(
        ICommandHandler batchHandler,
        IReadOnlyList<IDispatchable> commands,
        CancellationToken cancellationToken);

    // The result of a batch whose items all succeeded; with no items, the
    // result of an empty batch.
    public abstract OperationResult ComposeBatchResult(IReadOnlyList<OperationResult> itemResults);

    public abstract Type ExpectedResultType(bool isBatch);

    // A failure of any shape passes; only a success of the wrong type does not.
    public bool IsExpectedResult(OperationResult result, bool isBatch)
    {
        return result.IsFailure || ExpectedResultType(isBatch).IsInstanceOfType(result);
    }

    // The status every item agrees on; Ok when they differ or there are none.
    protected static OperationStatus SharedStatus(IReadOnlyList<OperationResult> itemResults)
    {
        if (itemResults.Count == 0)
        {
            return OperationStatus.Ok;
        }

        OperationStatus shared = itemResults[0].Status;
        for (var i = 1; i < itemResults.Count; i++)
        {
            if (itemResults[i].Status != shared)
            {
                return OperationStatus.Ok;
            }
        }

        return shared;
    }
}
