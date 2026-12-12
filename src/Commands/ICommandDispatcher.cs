using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// Dispatches commands through the shared command pipeline. The dispatcher is
/// the single public entry point for application code.
/// </summary>
/// <remarks>
/// All <c>SendAsync</c> overloads return an <see cref="OperationResult"/> /
/// <see cref="OperationResult{TValue}"/> — callers always await and observe
/// the outcome. <see cref="ValidateAsync"/> and
/// <see cref="ValidateBatchAsync{TCommand}"/> ask whether a dispatch would be
/// accepted: they run the same pipeline and the same validation, and stop
/// before any handler handles the command.
/// <para>
/// A command is routed by its runtime type, so a command known only as an
/// <see cref="IDispatchable"/> (a queued job, say) dispatches like any other.
/// </para>
/// </remarks>
public interface ICommandDispatcher
{
    /// <summary>
    /// Dispatches a command by its runtime type, whatever its result type.
    /// </summary>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>
    /// The operation outcome. For a command that produces a payload, the
    /// object is the handler's <see cref="OperationResult{TValue}"/>.
    /// </returns>
    /// <remarks>
    /// Use it for a command whose type is known only at runtime, or that
    /// produces no payload. A command typed as <see cref="ICommand{TResult}"/>
    /// at the call binds to <see cref="SendAsync{TResult}"/> instead, which
    /// returns the payload typed.
    /// </remarks>
    public Task<OperationResult> SendAsync(IDispatchable command, CancellationToken cancellationToken = default);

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
    /// Dispatches a batch of commands of one type, by their runtime type,
    /// whatever their result type.
    /// </summary>
    /// <typeparam name="TCommand">The list's element type.</typeparam>
    /// <param name="commands">The commands to dispatch.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the handler.</param>
    /// <returns>
    /// A single <see cref="OperationResult"/>: success when the batch
    /// completed, otherwise the failure that aborted it. For commands that
    /// produce a payload, the success is the
    /// <see cref="OperationResult{TValue}"/> of
    /// <see cref="IReadOnlyList{T}"/> that
    /// <see cref="SendBatchAsync{TCommand, TResult}"/> returns typed.
    /// </returns>
    /// <remarks>
    /// <para>
    /// A batch carries one command type: the type its items share at runtime,
    /// so a list of <see cref="IDispatchable"/> (queued jobs, say) dispatches
    /// like a typed one. Items of different types throw
    /// <see cref="ArgumentException"/> at the call.
    /// </para>
    /// <para>
    /// The batch always runs through the pipeline once as a single dispatch,
    /// so wrapping middleware (transactions, retry, telemetry, exception)
    /// covers the whole group regardless of how the items are processed.
    /// </para>
    /// <para>
    /// An empty batch changes nothing: it returns
    /// <see cref="OperationStatus.NotModified"/> without looking up a handler,
    /// so it needs none, and without entering the pipeline: no middleware runs
    /// and no span is recorded. The result is a plain <see cref="OperationResult"/>
    /// even for a result-bearing command, so <c>WithResult</c> or a cast to
    /// its typed list throws; use
    /// <see cref="SendBatchAsync{TCommand, TResult}"/> for a typed answer.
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
        where TCommand : class, IDispatchable;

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
    /// A batch carries one command type, as for
    /// <see cref="SendBatchAsync{TCommand}"/>: the type its items share at
    /// runtime. Items of different types throw <see cref="ArgumentException"/>
    /// at the call.
    /// </para>
    /// <para>
    /// The batch always runs through the pipeline once as a single dispatch,
    /// so wrapping middleware (transactions, retry, telemetry, exception)
    /// covers the whole group regardless of how the items are processed.
    /// </para>
    /// <para>
    /// An empty batch changes nothing: it returns
    /// <see cref="OperationStatus.NotModified"/> with an empty list, without
    /// looking up a handler or entering the pipeline (no middleware, no span).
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

    /// <summary>
    /// Validates a command without handling it: the dispatch runs through the
    /// pipeline like <c>SendAsync</c> and ends after the handler's
    /// <c>ValidateAsync</c>.
    /// </summary>
    /// <param name="command">The command to validate.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the validator.</param>
    /// <returns>
    /// <c>Ok</c> when the command is valid, otherwise the failure
    /// <c>SendAsync</c> would return for it. The result is a plain
    /// <see cref="OperationResult"/> whatever the command's result type.
    /// </returns>
    /// <remarks>
    /// Your middlewares run, and see <see cref="CommandContext.IsValidateOnly"/>
    /// set: a middleware that acts on a successful dispatch (commits, records,
    /// publishes) checks it. A valid result is a snapshot: <c>SendAsync</c>
    /// validates again, against the state at that time.
    /// </remarks>
    public Task<OperationResult> ValidateAsync(IDispatchable command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates a batch without handling it, exactly as
    /// <c>SendBatchAsync</c> validates it.
    /// </summary>
    /// <typeparam name="TCommand">The list's element type.</typeparam>
    /// <param name="commands">The commands to validate.</param>
    /// <param name="cancellationToken">Cancellation propagated to middleware and the validators.</param>
    /// <returns>
    /// <c>Ok</c> when the batch is valid, otherwise the validation failure
    /// <c>SendBatchAsync</c> would return for it. The result is a plain
    /// <see cref="OperationResult"/> whatever the command's result type.
    /// </returns>
    /// <remarks>
    /// With an <see cref="IBatchCommandHandler{TCommand}"/> registered, its
    /// <c>ValidateAsync</c> runs over the whole list; without one, every
    /// item's <c>ValidateAsync</c> runs, with errors keyed by index
    /// (<c>[2].field</c>). The batch carries one command type, exactly as for
    /// <see cref="SendBatchAsync{TCommand}"/>. An empty batch is valid: it
    /// returns <c>Ok</c> without looking up a handler or entering the pipeline.
    /// </remarks>
    public Task<OperationResult> ValidateBatchAsync<TCommand>(
        IReadOnlyList<TCommand> commands,
        CancellationToken cancellationToken = default)
        where TCommand : class, IDispatchable;
}
