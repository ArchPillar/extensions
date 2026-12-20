using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandDispatcherTests
{
    [Fact]
    public async Task SendAsync_ResultBearingHandlerCompletesAsynchronously_ReturnsItsResultAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<YieldCount, int, YieldCountHandler>());

        OperationResult<int> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new YieldCount(Fail: false)));

        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(7, result.Value);
    }

    [Fact]
    public async Task SendAsync_ResultBearingHandlerFaultsAsynchronously_ReturnsInternalServerErrorAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<YieldCount, int, YieldCountHandler>());

        OperationResult<int> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new YieldCount(Fail: true)));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public async Task SendAsync_ResultBearingHandlerCancelledByTheDispatch_PropagatesAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<YieldCount, int, YieldCountHandler>());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new YieldCount(Fail: false), cancellation.Token)));
    }

    [Fact]
    public async Task SendAsync_NoResultHandlerCompletesAsynchronously_ReturnsItsResultAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<YieldTouch, YieldTouchHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new YieldTouch()));

        Assert.Equal(OperationStatus.NoContent, result.Status);
    }

    [Fact]
    public async Task SendAsync_ResultBearingCommand_ReturnsCreatedAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<Guid> result = await dispatcher.SendAsync(new CreateOrder("cust-1", 3));

        Assert.True(result.IsSuccess);
        Assert.Equal(OperationStatus.Created, result.Status);
        Assert.NotEqual(Guid.Empty, result.Value);
    }

    [Fact]
    public async Task SendAsync_NoResultCommand_ReturnsNoContentAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CancelOrder, TestCancelOrderHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.True(result.IsSuccess);
        Assert.Equal(OperationStatus.NoContent, result.Status);
    }

    [Fact]
    public async Task SendAsync_ValidationFails_ReturnsBadRequestAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<Guid> result = await dispatcher.SendAsync(new CreateOrder("", 999));

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem);
        Assert.NotNull(result.Problem.Errors);
        Assert.Equal(2, result.Problem.Errors.Count);
    }

    [Fact]
    public async Task SendAsync_HandlerThrows_ReturnsInternalServerErrorAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<AlwaysThrow, AlwaysThrowHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new AlwaysThrow("boom"));

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        InvalidOperationException ex = Assert.IsType<InvalidOperationException>(result.Exception);
        Assert.Equal("boom", ex.Message);
        Assert.Equal("boom", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_HandlerThrowsOperationException_UnwrapsResultAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CancelOrder, ThrowingCancelHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal("Order missing", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_NullCommand_ThrowsAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CancelOrder, TestCancelOrderHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        await Assert.ThrowsAsync<ArgumentNullException>(() => dispatcher.SendAsync((ICommand)null!));
    }

    [Fact]
    public async Task SendAsync_TransientHandler_ValidatesAndHandlesWithOneInstanceAsync()
    {
        var log = new InstanceLog();
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<CancelOrder, InstanceRecordingHandler>(ServiceLifetime.Transient);
        });
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.Equal(2, log.Instances.Count);
        Assert.Same(log.Instances[0], log.Instances[1]);
    }

    [Fact]
    public async Task SendAsync_HandlerRegisteredTwice_LastRegistrationWinsAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<CancelOrder, TestCancelOrderHandler>();
            s.AddCommandHandler<CancelOrder, AcceptingCancelHandler>();
        });
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.Equal(OperationStatus.Accepted, result.Status);
    }

    private sealed class InstanceLog
    {
        public List<object> Instances { get; } = [];
    }

    private sealed class InstanceRecordingHandler(InstanceLog log) : CommandHandlerBase<CancelOrder>
    {
        public override Task ValidateAsync(CancelOrder command, Validation.IValidationContext context, CancellationToken cancellationToken)
        {
            log.Instances.Add(this);
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
        {
            log.Instances.Add(this);
            return NoContent();
        }
    }

    private sealed class AcceptingCancelHandler : CommandHandlerBase<CancelOrder>
    {
        public override Task ValidateAsync(CancelOrder command, Validation.IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
            => Accepted();
    }

    private sealed class ThrowingCancelHandler : CommandHandlerBase<CancelOrder>
    {
        public override Task ValidateAsync(CancelOrder command, Validation.IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CancelOrder command, CancellationToken cancellationToken)
        {
            EnsureFound<object>(null, "Order missing");
            return Ok();
        }
    }

    [Fact]
    public async Task SendAsync_HandlerWithoutValidateAsync_HandlesTheCommandAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Touch, TouchHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Touch()));

        Assert.Equal(OperationStatus.NoContent, result.Status);
    }

    [Fact]
    public async Task SendAsyncOfTResult_HandlerWithoutValidateAsync_HandlesTheCommandAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CountItems, int, CountItemsHandler>());

        OperationResult<int> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CountItems()));

        Assert.Equal(7, result.Value);
    }

    [Fact]
    public async Task SendAsync_ResultBearingCommandAsDispatchable_ReturnsTheHandlersTypedResultAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>());
        IDispatchable command = new CreateOrder("cust-1", 3);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(command));

        OperationResult<Guid> typed = Assert.IsType<OperationResult<Guid>>(result);
        Assert.Equal(OperationStatus.Created, typed.Status);
        Assert.NotEqual(Guid.Empty, typed.Value);
    }

    [Fact]
    public async Task SendAsync_InvalidResultBearingCommandAsDispatchable_ReturnsTheTypedCallsValidationFailureAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>());
        var command = new CreateOrder("", 999);
        IDispatchable job = command;

        OperationResult untyped = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(job));
        OperationResult<Guid> typed = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(command));

        Assert.Equal(OperationStatus.BadRequest, untyped.Status);
        Assert.NotNull(untyped.Problem?.Errors);
        Assert.Equal(typed.Problem?.Errors?.Keys, untyped.Problem.Errors.Keys);
    }

    [Fact]
    public async Task SendAsync_DerivedRecordOfARegisteredCommand_ReturnsHandlerMissingAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Rename, RenameHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new RenameWithReason("notes", "typo")));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains(typeof(RenameWithReason).FullName!, result.Problem?.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_ResultBearingCommandAsDispatchable_MiddlewareSeesTheTypedResultAsync()
    {
        var observer = new ResultObservingMiddleware();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>();
            services.AddSingleton<IPipelineMiddleware<CommandContext>>(observer);
        });
        IDispatchable command = new CreateOrder("cust-1", 3);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(command));

        Assert.IsType<OperationResult<Guid>>(observer.Seen);
    }

    [Fact]
    public void SendAsyncOfTResult_NullCommand_ThrowsBeforeReturningATask()
    {
        using IHost host = CommandTestHost.Create(_ => { });
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        Assert.Throws<ArgumentNullException>(() => { _ = dispatcher.SendAsync((ICommand<int>)null!); });
    }

    [Fact]
    public async Task SendAsync_NestedDispatchFails_ReturnsTheNestedFailureAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>();
            services.AddCommandHandler<ReorderOrder, Guid, ReorderOrderHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new ReorderOrder(CustomerId: "")));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem?.Errors);
        Assert.Contains("command.CustomerId", result.Problem.Errors);
    }

    [Fact]
    public async Task SendAsync_WithAToken_PassesItToEveryMiddlewareAndTheHandlerAsync()
    {
        var log = new TokenLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, TokenRecordingMiddleware>();
            services.AddCommandHandler<TokenProbe, TokenProbeHandler>();
        });
        using var cancellation = new CancellationTokenSource();

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TokenProbe(), cancellation.Token));

        CancellationToken[] expected = [cancellation.Token, cancellation.Token];
        Assert.Equal(expected, log.Tokens);
    }

    // Dispatches CreateOrder from inside its handler and unwraps the result, so the nested failure throws.
    private sealed record ReorderOrder(string CustomerId) : ICommand<Guid>;

    private sealed class ReorderOrderHandler(ICommandDispatcher dispatcher) : ICommandHandler<ReorderOrder, Guid>
    {
        public async Task<OperationResult<Guid>> HandleAsync(ReorderOrder command, CancellationToken cancellationToken)
        {
            Guid created = await dispatcher.SendAsync(new CreateOrder(command.CustomerId, 1), cancellationToken).UnwrapAsync();
            return OperationResult.Created(created);
        }
    }

    [Fact]
    public async Task SendAsync_HandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Forget, NullReturningHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Forget()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_missing", result.Problem?.Type);
        Assert.Contains(nameof(NullReturningHandler), result.Problem?.Detail, StringComparison.Ordinal);
        Assert.Contains("HandleAsync", result.Problem?.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsyncOfTResult_HandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<ForgetCount, int, NullReturningCountHandler>());

        OperationResult<int> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new ForgetCount()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_missing", result.Problem?.Type);
        Assert.Contains(nameof(NullReturningCountHandler), result.Problem?.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_HandlerReturnsNull_WrappingMiddlewareSeesTheFailureAsync()
    {
        var observer = new ResultObservingMiddleware();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<Forget, NullReturningHandler>();
            services.AddSingleton<IPipelineMiddleware<CommandContext>>(observer);
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Forget()));

        Assert.Equal(OperationStatus.InternalServerError, observer.Seen?.Status);
    }

    private sealed record Forget : ICommand;

    private sealed class NullReturningHandler : ICommandHandler<Forget>
    {
        public Task<OperationResult> HandleAsync(Forget command, CancellationToken cancellationToken)
            => Task.FromResult<OperationResult>(null!);
    }

    private sealed record ForgetCount : ICommand<int>;

    private sealed class NullReturningCountHandler : ICommandHandler<ForgetCount, int>
    {
        public Task<OperationResult<int>> HandleAsync(ForgetCount command, CancellationToken cancellationToken)
            => Task.FromResult<OperationResult<int>>(null!);
    }

    // Reads the result after the router ran, the way a transaction middleware decides commit or rollback.
    private sealed class ResultObservingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public OperationResult? Seen { get; private set; }

        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            await next(context, cancellationToken);
            Seen = context.Result;
        }
    }

    private sealed record Touch : ICommand;

    // Implements the interface directly, relying on its no-op ValidateAsync.
    private sealed class TouchHandler : ICommandHandler<Touch>
    {
        public Task<OperationResult> HandleAsync(Touch command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed record CountItems : ICommand<int>;

    private sealed class CountItemsHandler : ICommandHandler<CountItems, int>
    {
        public Task<OperationResult<int>> HandleAsync(CountItems command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Ok(7));
    }

    // Completes after a yield, so the dispatch's async layers suspend.
    private sealed record YieldCount(bool Fail) : ICommand<int>;

    private sealed class YieldCountHandler : ICommandHandler<YieldCount, int>
    {
        public async Task<OperationResult<int>> HandleAsync(YieldCount command, CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (command.Fail)
            {
                throw new InvalidOperationException("Count failed.");
            }

            return OperationResult.Ok(7);
        }
    }

    private sealed record YieldTouch : ICommand;

    private sealed class YieldTouchHandler : ICommandHandler<YieldTouch>
    {
        public async Task<OperationResult> HandleAsync(YieldTouch command, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return OperationResult.NoContent();
        }
    }
    // Not sealed, so a record can derive from it: the derived record is another command.
    private record Rename(string Name) : ICommand;

    private sealed record RenameWithReason(string Name, string Reason) : Rename(Name);

    private sealed class RenameHandler : ICommandHandler<Rename>
    {
        public Task<OperationResult> HandleAsync(Rename command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed class TokenLog
    {
        public List<CancellationToken> Tokens { get; } = [];
    }

    private sealed class TokenRecordingMiddleware(TokenLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.Tokens.Add(cancellationToken);
            return next(context, cancellationToken);
        }
    }

    private sealed record TokenProbe : ICommand;

    private sealed class TokenProbeHandler(TokenLog log) : ICommandHandler<TokenProbe>
    {
        public Task<OperationResult> HandleAsync(TokenProbe command, CancellationToken cancellationToken)
        {
            log.Tokens.Add(cancellationToken);
            return Task.FromResult(OperationResult.NoContent());
        }
    }
}
