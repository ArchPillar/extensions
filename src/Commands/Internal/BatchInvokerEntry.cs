using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands.Internal;

internal sealed class BatchInvokerEntry
{
    public BatchInvokerEntry(
        Type commandType,
        Func<IServiceProvider, IReadOnlyList<IDispatchable>, IValidationContext, CancellationToken, Task> validateBatchAsync,
        Func<IServiceProvider, IReadOnlyList<IDispatchable>, CancellationToken, Task<OperationResult>> invokeBatchAsync)
    {
        CommandType = commandType;
        ValidateBatchAsync = validateBatchAsync;
        InvokeBatchAsync = invokeBatchAsync;
    }

    public Type CommandType { get; }

    public Func<IServiceProvider, IReadOnlyList<IDispatchable>, IValidationContext, CancellationToken, Task> ValidateBatchAsync { get; }

    public Func<IServiceProvider, IReadOnlyList<IDispatchable>, CancellationToken, Task<OperationResult>> InvokeBatchAsync { get; }
}
