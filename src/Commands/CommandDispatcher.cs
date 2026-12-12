using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;

namespace ArchPillar.Extensions.Commands;

internal sealed class CommandDispatcher : ICommandDispatcher
{
    private readonly Pipeline<CommandContext> _pipeline;
    private readonly CommandRegistry _registry;

    public CommandDispatcher(Pipeline<CommandContext> pipeline, CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(registry);
        _pipeline = pipeline;
        _registry = registry;
    }

    public Task<OperationResult> SendAsync(IDispatchable command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync(CreateContext(command, isValidateOnly: false), cancellationToken);
    }

    public Task<OperationResult<TResult>> SendAsync<TResult>(
        ICommand<TResult> command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync<TResult>(CreateContext(command, isValidateOnly: false), cancellationToken);
    }

    public Task<OperationResult> SendBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, IDispatchable
    {
        ArgumentNullException.ThrowIfNull(commands);

        // An empty batch changes nothing: it needs no handler and never enters the pipeline.
        if (commands.Count == 0)
        {
            return Task.FromResult(OperationResult.NotModified());
        }

        return RunAsync(CreateBatchContext(commands, isValidateOnly: false), cancellationToken);
    }

    public Task<OperationResult<IReadOnlyList<TResult>>> SendBatchAsync<TCommand, TResult>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand<TResult>
    {
        ArgumentNullException.ThrowIfNull(commands);

        // An empty batch changes nothing: it needs no handler and never enters the pipeline.
        if (commands.Count == 0)
        {
            return Task.FromResult<OperationResult<IReadOnlyList<TResult>>>(new() { Status = OperationStatus.NotModified, Value = [] });
        }

        return RunAsync<IReadOnlyList<TResult>>(CreateBatchContext(commands, isValidateOnly: false), cancellationToken);
    }

    public Task<OperationResult> ValidateAsync(IDispatchable command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return RunAsync(CreateContext(command, isValidateOnly: true), cancellationToken);
    }

    public Task<OperationResult> ValidateBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, IDispatchable
    {
        ArgumentNullException.ThrowIfNull(commands);

        // An empty batch is valid: it needs no handler and never enters the pipeline.
        if (commands.Count == 0)
        {
            return Task.FromResult(OperationResult.Ok());
        }

        return RunAsync(CreateBatchContext(commands, isValidateOnly: true), cancellationToken);
    }

    // Every dispatch that reaches the pipeline ends with a result
    // (DispatchValidationMiddleware fills in a missing one). The public methods
    // check their arguments before calling these, so a bad argument throws at
    // the call, not from the task.
    private async Task<OperationResult> RunAsync(CommandContext context, CancellationToken cancellationToken)
    {
        await _pipeline.ExecuteAsync(context, cancellationToken);
        return context.Result!;
    }

    // CommandContext.Result rejects a success of the wrong type where it is
    // set, so lifting only changes the type of a failure. It awaits the
    // pipeline itself: going through RunAsync would cost a second task.
    private async Task<OperationResult<TResult>> RunAsync<TResult>(CommandContext context, CancellationToken cancellationToken)
    {
        await _pipeline.ExecuteAsync(context, cancellationToken);
        return context.Result!.WithResult<TResult>();
    }

    // The registration is found here, before the pipeline, so the telemetry
    // middleware (the first one) already has the span name it carries.
    private CommandContext CreateContext(IDispatchable command, bool isValidateOnly)
    {
        _registry.TryGet(command.GetType(), out CommandRegistration? registration);
        return new CommandContext(command, registration) { IsValidateOnly = isValidateOnly };
    }

    private CommandContext CreateBatchContext<TCommand>(IReadOnlyList<TCommand> commands, bool isValidateOnly)
        where TCommand : class, IDispatchable
    {
        TCommand[] batch = CopyBatch(commands);
        Type commandType = BatchCommandType(batch);
        _registry.TryGet(commandType, out CommandRegistration? registration);
        return new CommandContext(batch, commandType, registration) { IsValidateOnly = isValidateOnly };
    }

    // The one copy of the caller's list: the dispatch runs async, so the
    // caller's list must not be able to change under it.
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

    // A batch is looked up by its items' runtime type, which they all share.
    // The public methods end an empty batch before it gets here.
    private static Type BatchCommandType<TCommand>(TCommand[] commands)
        where TCommand : class
    {
        Type commandType = commands[0].GetType();
        for (var i = 1; i < commands.Length; i++)
        {
            Type itemType = commands[i].GetType();
            if (itemType != commandType)
            {
                throw new ArgumentException(
                    $"A batch carries one command type: the command at index {i} is {itemType.FullName}, the first is {commandType.FullName}.",
                    nameof(commands));
            }
        }

        return commandType;
    }
}
