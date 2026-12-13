using System.Reflection;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandHandlerBaseTests
{
    public enum Outcome
    {
        Success,
        Ok,
        NotFound,
        Unauthorized,
        Forbidden,
        BadRequest,
        EnsureFoundFails,
        EnsureFails,
        EnsureAuthorizedFails,
        EnsureNoConflictFails,
    }

    [Theory]
    [InlineData(Outcome.Success, OperationStatus.Accepted)]
    [InlineData(Outcome.Ok, OperationStatus.Ok)]
    [InlineData(Outcome.NotFound, OperationStatus.NotFound)]
    [InlineData(Outcome.Unauthorized, OperationStatus.Unauthorized)]
    [InlineData(Outcome.Forbidden, OperationStatus.Forbidden)]
    [InlineData(Outcome.BadRequest, OperationStatus.BadRequest)]
    [InlineData(Outcome.EnsureFoundFails, OperationStatus.NotFound)]
    [InlineData(Outcome.EnsureFails, OperationStatus.PreconditionFailed)]
    [InlineData(Outcome.EnsureAuthorizedFails, OperationStatus.Forbidden)]
    [InlineData(Outcome.EnsureNoConflictFails, OperationStatus.Conflict)]
    public async Task SendAsync_HandlerUsesABaseHelper_ReturnsItsStatusAsync(Outcome outcome, OperationStatus expected)
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Respond, RespondHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Respond(outcome)));

        Assert.Equal(expected, result.Status);
    }

    [Theory]
    [InlineData(Outcome.Success, OperationStatus.Accepted)]
    [InlineData(Outcome.Ok, OperationStatus.Ok)]
    [InlineData(Outcome.NotFound, OperationStatus.NotFound)]
    [InlineData(Outcome.Unauthorized, OperationStatus.Unauthorized)]
    [InlineData(Outcome.Forbidden, OperationStatus.Forbidden)]
    [InlineData(Outcome.BadRequest, OperationStatus.BadRequest)]
    [InlineData(Outcome.EnsureFoundFails, OperationStatus.NotFound)]
    [InlineData(Outcome.EnsureFails, OperationStatus.PreconditionFailed)]
    [InlineData(Outcome.EnsureAuthorizedFails, OperationStatus.Forbidden)]
    [InlineData(Outcome.EnsureNoConflictFails, OperationStatus.Conflict)]
    public async Task SendAsyncOfTResult_HandlerUsesABaseHelper_ReturnsItsStatusAsync(Outcome outcome, OperationStatus expected)
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<RespondWithNumber, int, RespondWithNumberHandler>());

        OperationResult<int> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new RespondWithNumber(outcome)));

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public void ValidateAsync_DeclaredByTheBaseClasses_IsAbstract()
    {
        MethodInfo? noResult = typeof(CommandHandlerBase<>).GetMethod(nameof(CommandHandlerBase<>.ValidateAsync));
        MethodInfo? resultBearing = typeof(CommandHandlerBase<,>).GetMethod(nameof(CommandHandlerBase<,>.ValidateAsync));

        Assert.True(noResult?.IsAbstract);
        Assert.True(resultBearing?.IsAbstract);
    }

    private sealed record Respond(Outcome Outcome) : ICommand;

    // Runs every assert helper, so each Ensure* outcome fails at its own helper.
    private sealed class RespondHandler : CommandHandlerBase<Respond>
    {
        public override Task ValidateAsync(Respond command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Respond command, CancellationToken cancellationToken)
        {
            EnsureFound(command.Outcome == Outcome.EnsureFoundFails ? null : command);
            Ensure(command.Outcome != Outcome.EnsureFails, OperationStatus.PreconditionFailed, "The precondition failed.");
            EnsureAuthorized(command.Outcome != Outcome.EnsureAuthorizedFails, "Not yours.");
            EnsureNoConflict(command.Outcome != Outcome.EnsureNoConflictFails, "Already done.");

            OperationResult result = command.Outcome switch
            {
                Outcome.Ok => Ok(),
                Outcome.NotFound => NotFound("Missing."),
                Outcome.Unauthorized => Unauthorized("Sign in first."),
                Outcome.Forbidden => Forbidden("Not yours."),
                Outcome.BadRequest => BadRequest("Malformed."),
                _ => Accepted(),
            };
            return Task.FromResult(result);
        }
    }

    private sealed record RespondWithNumber(Outcome Outcome) : ICommand<int>;

    private sealed class RespondWithNumberHandler : CommandHandlerBase<RespondWithNumber, int>
    {
        public override Task ValidateAsync(RespondWithNumber command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<int>> HandleAsync(RespondWithNumber command, CancellationToken cancellationToken)
        {
            EnsureFound(command.Outcome == Outcome.EnsureFoundFails ? null : command);
            Ensure(command.Outcome != Outcome.EnsureFails, OperationStatus.PreconditionFailed, "The precondition failed.");
            EnsureAuthorized(command.Outcome != Outcome.EnsureAuthorizedFails, "Not yours.");
            EnsureNoConflict(command.Outcome != Outcome.EnsureNoConflictFails, "Already done.");

            OperationResult<int> result = command.Outcome switch
            {
                Outcome.Ok => Ok(42),
                Outcome.NotFound => NotFound("Missing."),
                Outcome.Unauthorized => Unauthorized("Sign in first."),
                Outcome.Forbidden => Forbidden("Not yours."),
                Outcome.BadRequest => BadRequest("Malformed."),
                _ => Accepted(42),
            };
            return Task.FromResult(result);
        }
    }
}
