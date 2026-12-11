using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandDispatcherTests
{
    [Fact]
    public async Task SendAsync_ResultBearingCommand_ReturnsCreatedAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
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
        using IHost host = CommandsTestHost.Create(s =>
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
        using IHost host = CommandsTestHost.Create(s =>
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
        using IHost host = CommandsTestHost.Create(s =>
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
    }

    [Fact]
    public async Task SendAsync_HandlerThrowsOperationException_UnwrapsResultAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<CancelOrder, ThrowingCancelHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.False(result.IsSuccess);
        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task SendAsync_NoHandlerRegistered_ReturnsInternalServerErrorAsync()
    {
        using IHost host = CommandsTestHost.Create(_ => { });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CancelOrder(Guid.NewGuid()));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Exception);
    }

    [Fact]
    public async Task SendAsync_NullCommand_ThrowsAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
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
        using IHost host = CommandsTestHost.Create(s =>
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
        using IHost host = CommandsTestHost.Create(s =>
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
}
