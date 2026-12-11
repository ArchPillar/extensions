using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands;

internal sealed class CommandDispatcher : ICommandDispatcher
{
    private readonly Pipeline<CommandContext> _pipeline;

    public CommandDispatcher(Pipeline<CommandContext> pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = pipeline;
    }

    public async Task<OperationResult> SendAsync(ICommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var context = new CommandContext(command);
        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);

        return context.Result
            ?? OperationResult.Failure(
                OperationStatus.InternalServerError,
                "internal_error",
                "Internal Server Error",
                "Command pipeline produced no result.");
    }

    public async Task<OperationResult<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var context = new CommandContext(command);
        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);

        return context.Result switch
        {
            OperationResult<TResult> typed => typed,
            OperationFailure failure => failure,
            _ => OperationResult.Failure(
                OperationStatus.InternalServerError,
                "internal_error",
                "Internal Server Error",
                "Command pipeline produced no result."),
        };
    }

    public async Task<OperationResult> SendBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand
    {
        ArgumentNullException.ThrowIfNull(commands);

        if (commands.Count == 0)
        {
            return OperationResult.NoContent();
        }

        var context = new CommandContext(CopyBatch(commands), typeof(TCommand));
        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);

        return context.Result
            ?? OperationResult.Failure(
                OperationStatus.InternalServerError,
                "internal_error",
                "Internal Server Error",
                "Batch pipeline produced no result.");
    }

    public async Task<OperationResult<IReadOnlyList<TResult>>> SendBatchAsync<TCommand, TResult>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand<TResult>
    {
        ArgumentNullException.ThrowIfNull(commands);

        if (commands.Count == 0)
        {
            return OperationResult.Ok<IReadOnlyList<TResult>>([]);
        }

        var context = new CommandContext(CopyBatch(commands), typeof(TCommand));
        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);

        return context.Result switch
        {
            OperationResult<IReadOnlyList<TResult>> typed => typed,
            { IsFailure: true } failure => failure.WithResult<IReadOnlyList<TResult>>(),
            _ => OperationResult.Failure(
                OperationStatus.InternalServerError,
                "internal_error",
                "Internal Server Error",
                "Batch pipeline produced an unexpected result shape."),
        };
    }

    // The one copy of the caller's list: the dispatch runs async, so the
    // caller's list must not be able to change under it. The array is also
    // what the registration casts back to IReadOnlyList<TCommand>.
    private static TCommand[] CopyBatch<TCommand>(IReadOnlyList<TCommand> commands)
        where TCommand : class
    {
        var copy = new TCommand[commands.Count];
        for (var i = 0; i < commands.Count; i++)
        {
            copy[i] = commands[i] ?? throw new ArgumentNullException(nameof(commands), $"The command at index {i} is null.");
        }

        return copy;
    }
}
