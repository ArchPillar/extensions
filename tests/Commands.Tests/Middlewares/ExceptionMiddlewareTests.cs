using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Middlewares;

public class ExceptionMiddlewareTests
{
    [Fact]
    public async Task SendAsyncOfTResult_HandlerThrowsOperationExceptionWithOtherTypedResult_ReturnsThatFailureAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<RenameThing, Guid, RenameThingHandler>());

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new RenameThing()));

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(RenameThingHandler.Detail, result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_OperationExceptionWithSuccessResult_IsAnUnhandledExceptionAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<ThrowSuccess, ThrowSuccessHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new ThrowSuccess()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<OperationException>(result.Exception);
    }

    [Fact]
    public async Task SendAsync_HandlerThrowsOperationCanceled_PropagatesAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Cancelled, CancelledHandler>());

        await Assert.ThrowsAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Cancelled())));
    }

    private sealed record RenameThing : ICommand<Guid>;

    // Unwraps a failed result of another type, as a handler does with a
    // nested dispatch or a lookup.
    private sealed class RenameThingHandler : CommandHandlerBase<RenameThing, Guid>
    {
        public const string Detail = "No thing has that name.";

        public override Task ValidateAsync(RenameThing command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<Guid>> HandleAsync(RenameThing command, CancellationToken cancellationToken)
        {
            OperationResult<string> lookup = NotFound(Detail);
            return Ok(Guid.Parse(lookup.Unwrap()));
        }
    }

    private sealed record ThrowSuccess : ICommand;

    private sealed class ThrowSuccessHandler : CommandHandlerBase<ThrowSuccess>
    {
        public override Task ValidateAsync(ThrowSuccess command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(ThrowSuccess command, CancellationToken cancellationToken)
            => throw new OperationException(OperationResult.Ok());
    }

    private sealed record Cancelled : ICommand;

    private sealed class CancelledHandler : CommandHandlerBase<Cancelled>
    {
        public override Task ValidateAsync(Cancelled command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Cancelled command, CancellationToken cancellationToken)
            => throw new OperationCanceledException();
    }
}
