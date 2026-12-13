// SKILL-GENERATED (archpillar-commands). Scenario: a middleware that runs every command dispatch inside an IUnitOfWork, committing on success and rolling back on any failure.
// Regenerate by giving a fresh agent tools/skill-oracle/commands/scenarios.md and the skill, in an
// isolated folder outside the repository.

using ArchPillar.Extensions.Commands;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Oracle.Fakes;

namespace Oracle.UnitOfWork;

public sealed class UnitOfWorkMiddleware(IUnitOfWork unitOfWork) : IPipelineMiddleware<CommandContext>
{
    public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
    {
        // A validate-only dispatch writes nothing: no unit of work to commit.
        if (context.IsValidateOnly)
        {
            return next(context, cancellationToken);
        }

        return RunInUnitOfWorkAsync(context, next, cancellationToken);
    }

    private async Task RunInUnitOfWorkAsync(
        CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            await next(context, cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }

        if (context.Result is { IsSuccess: true })
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        else
        {
            await unitOfWork.RollbackAsync(cancellationToken);
        }
    }
}

public static class UnitOfWorkModule
{
    public static IServiceCollection AddUnitOfWork(IServiceCollection services)
    {
        services.AddPipelineMiddleware<CommandContext, UnitOfWorkMiddleware>();
        return services;
    }
}
