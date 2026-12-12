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

    public Task<OperationResult> SendAsync(ICommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync(new CommandContext(command), cancellationToken);
    }

    public async Task<OperationResult<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OperationResult result = await RunAsync(new CommandContext(command), cancellationToken).ConfigureAwait(false);
        return result.WithResult<TResult>();
    }

    public Task<OperationResult> SendBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand
    {
        ArgumentNullException.ThrowIfNull(commands);

        return RunAsync(new CommandContext(CopyBatch(commands), typeof(TCommand)), cancellationToken);
    }

    public async Task<OperationResult<IReadOnlyList<TResult>>> SendBatchAsync<TCommand, TResult>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand<TResult>
    {
        ArgumentNullException.ThrowIfNull(commands);

        OperationResult result = await RunAsync(new CommandContext(CopyBatch(commands), typeof(TCommand)), cancellationToken).ConfigureAwait(false);
        return result.WithResult<IReadOnlyList<TResult>>();
    }

    public Task<OperationResult> ValidateAsync(IDispatchable command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync(new CommandContext(command) { IsValidateOnly = true }, cancellationToken);
    }

    public Task<OperationResult> ValidateBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, IDispatchable
    {
        ArgumentNullException.ThrowIfNull(commands);

        return RunAsync(new CommandContext(CopyBatch(commands), typeof(TCommand)) { IsValidateOnly = true }, cancellationToken);
    }

    // Every dispatch ends with a result (DispatchValidationMiddleware fills in
    // a missing one), and CommandContext.Result rejects a success of the wrong
    // type where it is set, so the typed overloads only lift failures.
    private async Task<OperationResult> RunAsync(CommandContext context, CancellationToken cancellationToken)
    {
        await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        return context.Result!;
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
