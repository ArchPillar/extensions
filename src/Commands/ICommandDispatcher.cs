using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// Dispatches commands through the shared command pipeline. The dispatcher is
/// the single public entry point for application code.
/// </summary>
/// <remarks>
/// All <c>SendAsync</c> overloads return an <see cref="OperationResult"/> /
/// <see cref="OperationResult{TValue}"/> — callers always await and observe
/// the outcome.
/// </remarks>
public interface ICommandDispatcher
{
    /// <summary>
    /// Dispatches a command that produces no payload.
    /// </summary>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>The operation outcome.</returns>
    public Task<OperationResult> SendAsync(ICommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a command that produces a payload of type
    /// <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="TResult">The payload type.</typeparam>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>The operation outcome with payload.</returns>
    public Task<OperationResult<TResult>> SendAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a batch of no-result commands.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <param name="commands">The commands to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>
    /// A single <see cref="OperationResult"/>: success when the batch
    /// completed, otherwise the failure that aborted it.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The batch always runs through the pipeline once as a single dispatch,
    /// so wrapping middleware (transactions, retry, telemetry, exception)
    /// covers the whole group regardless of how the items are processed.
    /// </para>
    /// <para>
    /// An empty batch has nothing to run: it returns <c>Ok</c> without
    /// running your middlewares or any handler.
    /// </para>
    /// <para>
    /// When an <see cref="IBatchCommandHandler{TCommand}"/> is registered the
    /// router calls its <c>ValidateAsync</c> over the whole list and, on
    /// success, its <c>HandleBatchAsync</c>. The batch handler owns both
    /// validation and processing.
    /// </para>
    /// <para>
    /// When no batch handler is registered, the router iterates the input
    /// list internally and runs the per-command
    /// <see cref="ICommandHandler{TCommand}"/> for each item. Every item is
    /// validated before any is handled: a validation failure carries every
    /// item's errors keyed by index (<c>[2].field</c>, or <c>[2]</c> for an
    /// error with no field), and no item is handled. Handling then stops at the
    /// first failure, which gets an <c>index</c> extension naming the failed
    /// item; the items before it stay handled unless your wrapping middleware
    /// rolls them back (e.g. a transaction middleware seeing the failed
    /// <see cref="OperationResult"/>). On success the status is the one every
    /// item returned, or <c>Ok</c> when they differ.
    /// </para>
    /// </remarks>
    public Task<OperationResult> SendBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand;

    /// <summary>
    /// Dispatches a batch of result-bearing commands.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The payload type.</typeparam>
    /// <param name="commands">The commands to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>
    /// A single <see cref="OperationResult{TValue}"/>: success carrying the
    /// per-command payloads in input order, otherwise the failure that
    /// aborted the batch.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The batch always runs through the pipeline once as a single dispatch,
    /// so wrapping middleware (transactions, retry, telemetry, exception)
    /// covers the whole group regardless of how the items are processed.
    /// </para>
    /// <para>
    /// An empty batch has nothing to run: it returns <c>Ok</c> with an empty
    /// list, without running your middlewares or any handler.
    /// </para>
    /// <para>
    /// When an <see cref="IBatchCommandHandler{TCommand, TResult}"/> is
    /// registered the router calls its <c>ValidateAsync</c> over the whole
    /// list and, on success, its <c>HandleBatchAsync</c>. The batch handler
    /// owns both validation and processing.
    /// </para>
    /// <para>
    /// When no batch handler is registered, the router iterates the input
    /// list internally and runs the per-command
    /// <see cref="ICommandHandler{TCommand, TResult}"/> for each item, with the
    /// same rules as the no-result overload: every item validated first,
    /// errors keyed by index, handling stops at the first failure, which gets
    /// an <c>index</c> extension. On success the result carries every item's
    /// payload in input order, with the status every item returned, or
    /// <c>Ok</c> when they differ.
    /// </para>
    /// </remarks>
    public Task<OperationResult<IReadOnlyList<TResult>>> SendBatchAsync<TCommand, TResult>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, ICommand<TResult>;
}
