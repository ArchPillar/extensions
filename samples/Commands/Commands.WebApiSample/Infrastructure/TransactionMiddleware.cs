using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Pipelines;
using Commands.WebApiSample.Notes;
using Microsoft.EntityFrameworkCore.Storage;

namespace Commands.WebApiSample.Infrastructure;

/// <summary>
/// Wraps every command dispatch in a database transaction: commits when the
/// command produces a successful <c>OperationResult</c>, rolls back on any
/// failure or thrown exception. Validation runs inside the router, so the
/// transaction covers both the validation reads and the handler's writes. A
/// validate-only dispatch writes nothing and runs without a transaction.
/// </summary>
/// <remarks>
/// A command dispatched from inside a handler runs in a savepoint of the outer
/// transaction, so its failure undoes only its own writes. A savepoint rollback
/// does not reset the entities EF Core tracks in memory.
/// </remarks>
internal sealed class TransactionMiddleware(NotesDbContext context, ILogger<TransactionMiddleware> logger)
    : IPipelineMiddleware<CommandContext>
{
    public Task InvokeAsync(
        CommandContext commandContext,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commandContext);
        ArgumentNullException.ThrowIfNull(next);

        // A validate-only dispatch writes nothing: no transaction to commit.
        if (commandContext.IsValidateOnly)
        {
            return next(commandContext, cancellationToken);
        }

        IDbContextTransaction? outer = context.Database.CurrentTransaction;
        if (outer is null)
        {
            return RunInTransactionAsync(commandContext, next, cancellationToken);
        }

        if (outer.SupportsSavepoints)
        {
            return RunInSavepointAsync(outer, commandContext, next, cancellationToken);
        }

        // No savepoints: join the outer transaction, whose dispatch decides.
        return next(commandContext, cancellationToken);
    }

    private async Task RunInTransactionAsync(
        CommandContext commandContext,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction =
            await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            await next(commandContext, cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        if (commandContext.Result is { IsSuccess: true })
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            LogRollback(commandContext);
            await transaction.RollbackAsync(cancellationToken);
        }
    }

    private async Task RunInSavepointAsync(
        IDbContextTransaction transaction,
        CommandContext commandContext,
        PipelineDelegate<CommandContext> next,
        CancellationToken cancellationToken)
    {
        // Unique per nesting level, and within SQL Server's 32-character limit.
        var savepoint = "command_" + Guid.NewGuid().ToString("N")[..24];
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);

        try
        {
            await next(commandContext, cancellationToken);
        }
        catch
        {
            await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
            throw;
        }

        if (commandContext.Result is { IsSuccess: true })
        {
            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
        }
        else
        {
            LogRollback(commandContext);
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
        }
    }

    private void LogRollback(CommandContext commandContext)
    {
        logger.LogInformation(
            "Rolling back {CommandType}: status={Status}",
            commandContext.CommandType.Name,
            commandContext.Result?.Status);
    }
}
