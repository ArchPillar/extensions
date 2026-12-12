using System.Diagnostics;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Pipelines;
using ArchPillar.Extensions.Operations;

namespace ArchPillar.Extensions.Commands;

/// <summary>
/// The pipeline context flowing through <see cref="ICommandDispatcher"/>.
/// Carries the command being dispatched, an output slot for the
/// <see cref="OperationResult"/>, and a <see cref="ValidationContext"/>
/// populated by the router when it calls the handler's
/// <c>ValidateAsync</c> ahead of <c>HandleAsync</c>.
/// </summary>
/// <remarks>
/// The pipeline is shared across all command types — middlewares see this
/// untyped context and can branch on <see cref="CommandType"/> when they need
/// per-command behavior.
/// </remarks>
public sealed class CommandContext : IPipelineContext
{
    internal CommandContext(IDispatchable command, CommandRegistration? registration)
    {
        ArgumentNullException.ThrowIfNull(command);
        Command = command;
        CommandType = command.GetType();
        Registration = registration;
        Validation = new ValidationContext();
    }

    // The pipeline runs once around the whole batch, so middlewares (transactions,
    // telemetry, exceptions) wrap the group rather than each item.
    internal CommandContext(IReadOnlyList<IDispatchable> commands, Type commandType, CommandRegistration? registration)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(commandType);

        BatchCommands = commands;
        CommandType = commandType;
        Registration = registration;
        Validation = new ValidationContext();
    }

    /// <summary>
    /// The command being dispatched in single mode; <c>null</c> when this
    /// context represents a batch (see <see cref="BatchCommands"/>).
    /// </summary>
    public IDispatchable? Command { get; }

    /// <summary>
    /// The commands being dispatched as a batch; <c>null</c> in single mode.
    /// Middlewares can use <see cref="IsBatch"/> to branch.
    /// </summary>
    public IReadOnlyList<IDispatchable>? BatchCommands { get; }

    /// <summary><c>true</c> when this context represents a batch dispatch.</summary>
    public bool IsBatch => BatchCommands is not null;

    /// <summary>
    /// <c>true</c> when the dispatch only validates
    /// (<see cref="ICommandDispatcher.ValidateAsync"/>,
    /// <see cref="ICommandDispatcher.ValidateBatchAsync{TCommand}"/>): the
    /// router runs the command's validation and ends with its failure or
    /// <c>Ok</c>; no handler handles the command. A middleware that acts on a
    /// successful dispatch — commits a transaction, records, publishes —
    /// checks this flag.
    /// </summary>
    public bool IsValidateOnly { get; internal init; }

    /// <summary>
    /// The runtime type of the dispatched command; for a batch, the type its
    /// items share (the list's element type when the batch is empty).
    /// </summary>
    public Type CommandType { get; }

    /// <summary>
    /// The accumulated validation context populated by the router immediately
    /// before dispatch.
    /// <list type="bullet">
    /// <item><description><b>Single mode</b> — receives the per-command
    /// <c>ICommandHandler.ValidateAsync</c> output.</description></item>
    /// <item><description><b>Batch mode with a batch handler registered</b> —
    /// receives the batch handler's <c>IBatchCommandHandler.ValidateAsync</c>
    /// output (one shared accumulator across the whole list).</description></item>
    /// <item><description><b>Batch mode without a batch handler</b> —
    /// receives every item's errors, keyed by the item's index:
    /// <c>[2].field</c>, or <c>[2]</c> for an error with no field. Each item's
    /// validator sees only its own errors.</description></item>
    /// </list>
    /// </summary>
    public IValidationContext Validation { get; }

    /// <summary>
    /// The outcome of the dispatch. A validate-only dispatch carries the
    /// validation failure or <c>Ok</c>. In single mode it carries the
    /// per-command outcome. In batch mode it carries the batch handler's
    /// return value, or, without a batch handler, the validation failure, the
    /// first item's handler failure (with an <c>index</c> extension), or the
    /// result composed from every item (the typed list of values for a
    /// result-bearing command). The dispatcher reads this slot after
    /// <see cref="Pipeline{T}.ExecuteAsync"/> completes; wrapping
    /// middlewares (transaction commit/rollback, retry) can branch on it.
    /// </summary>
    /// <remarks>
    /// A middleware that ends the dispatch early sets this slot. A failure of
    /// any shape is accepted; a success must have the command's result type:
    /// an <see cref="OperationResult{TValue}"/> of the command's result for a
    /// result-bearing command, of a read-only list of them for its batch.
    /// Setting a success of the wrong type throws at once, so the middlewares
    /// wrapping yours see an exception rather than a success (a transaction
    /// rolls back), and the caller gets a 500 with problem type
    /// <c>command_result_type_mismatch</c>. A dispatch that ends with no
    /// result fails with a 500 <c>command_result_missing</c>; a handler that
    /// returns <c>null</c> gets the same failure from the router, naming the
    /// handler, so your middlewares see it.
    /// <para>
    /// A validate-only dispatch (<see cref="IsValidateOnly"/>) accepts any
    /// result: it ends with the router's plain <c>Ok</c> even for a
    /// result-bearing command, and returns to the caller as an
    /// <see cref="OperationResult"/>. A typed success a middleware sets there
    /// is returned as it is.
    /// </para>
    /// </remarks>
    /// <exception cref="OperationException">
    /// Thrown when the value is a success whose type is not the command's
    /// result type; it carries the <c>command_result_type_mismatch</c> failure.
    /// </exception>
    public OperationResult? Result
    {
        get;
        set
        {
            if (value is not null && !IsValidateOnly && Registration is { } registration && !registration.IsExpectedResult(value, IsBatch))
            {
                throw new OperationException(DispatchFailures.ResultTypeMismatch(
                    CommandType,
                    registration.ExpectedResultType(IsBatch),
                    value.GetType()));
            }

            field = value;
        }
    }

    // The command type's registration, found by the dispatcher; null when none
    // is registered, and DispatchValidationMiddleware then ends the dispatch.
    // The router dispatches through it, and Result checks successes against it.
    internal CommandRegistration? Registration { get; }

    /// <inheritdoc/>
    public string OperationName => Registration?.OperationName ?? CommandRegistration.OperationNameOf(CommandType);

    /// <inheritdoc/>
    public ActivityKind ActivityKind => ActivityKind.Internal;

    /// <inheritdoc/>
    public ActivityContext ParentContext => default;

    /// <inheritdoc/>
    public void EnrichActivity(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        activity.SetTag(CommandActivitySource.CommandTypeTag, CommandType.FullName);
        if (BatchCommands is not null)
        {
            activity.SetTag("command.batch.size", BatchCommands.Count);
        }

        if (IsValidateOnly)
        {
            activity.SetTag("command.validate_only", true);
        }
    }
}
