using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class BatchDispatcherTests
{
    private sealed record AddItem(string Name) : ICommand;

    private sealed class AddItemHandler : CommandHandlerBase<AddItem>
    {
        public override Task ValidateAsync(AddItem command, IValidationContext context, CancellationToken cancellationToken)
        {
            context.NotEmpty(command.Name);
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(AddItem command, CancellationToken cancellationToken)
            => NoContent();
    }

    private sealed class TrackingBatchHandler : IBatchCommandHandler<AddItem>
    {
        private readonly BatchInvocationLog _log;

        public TrackingBatchHandler(BatchInvocationLog log)
        {
            _log = log;
        }

        public Task ValidateAsync(IReadOnlyList<AddItem> commands, IValidationContext validation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(validation);

            for (var i = 0; i < commands.Count; i++)
            {
                if (string.IsNullOrEmpty(commands[i].Name))
                {
                    validation.AddError($"commands[{i}].Name", new OperationError(
                        "required",
                        $"commands[{i}].Name is required.",
                        OperationStatus.BadRequest));
                }
            }

            return Task.CompletedTask;
        }

        public Task<OperationResult> HandleBatchAsync(
            IReadOnlyList<AddItem> commands,
            CancellationToken cancellationToken)
        {
            _log.Received.AddRange(commands);
            _log.LastList = commands;
            return Task.FromResult(OperationResult.NoContent());
        }
    }

    private sealed class BatchInvocationLog
    {
        public List<AddItem> Received { get; } = [];

        public IReadOnlyList<AddItem>? LastList { get; set; }
    }

    private sealed record Square(int Number) : ICommand<int>;

    private sealed class SquareHandler : CommandHandlerBase<Square, int>
    {
        public override Task ValidateAsync(Square command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<int>> HandleAsync(Square command, CancellationToken cancellationToken)
            => Ok(command.Number * command.Number);
    }

    private sealed class SquareBatchHandler : IBatchCommandHandler<Square, int>
    {
        public Task<OperationResult<IReadOnlyList<int>>> HandleBatchAsync(IReadOnlyList<Square> commands, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commands);
            return OperationResult.Created<IReadOnlyList<int>>([.. commands.Select(command => -command.Number)]);
        }
    }

    private sealed record Register(string Name) : ICommand;

    // Created for a new name, Ok for one that already existed.
    private sealed class RegisterHandler : CommandHandlerBase<Register>
    {
        public override Task ValidateAsync(Register command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Register command, CancellationToken cancellationToken)
            => command.Name.StartsWith("new", StringComparison.Ordinal) ? Created() : Ok();
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_ItemByItem_ReturnsValuesInOrderAsync()
    {
        using IHost host = CommandsTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<IReadOnlyList<int>> result = await dispatcher.SendBatchAsync<Square, int>([new(1), new(2), new(3)]);

        Assert.True(result.IsSuccess);
        Assert.Equal([1, 4, 9], result.Value);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_BatchHandler_ReturnsItsResultAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<Square, int, SquareHandler>();
            s.AddBatchCommandHandler<Square, int, SquareBatchHandler>();
        });
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<IReadOnlyList<int>> result = await dispatcher.SendBatchAsync<Square, int>([new(1), new(2)]);

        Assert.Equal(OperationStatus.Created, result.Status);
        Assert.Equal([-1, -2], result.Value);
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandler_ReceivesACopyOfTheCallersListAsync()
    {
        var log = new BatchInvocationLog();
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        List<AddItem> callerList = [new("a"), new("b")];

        await dispatcher.SendBatchAsync(callerList);

        Assert.NotNull(log.LastList);
        Assert.NotSame(callerList, log.LastList);
        Assert.Equal(callerList, log.LastList);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_AllItemsCreated_ReturnsCreatedAsync()
    {
        using IHost host = CommandsTestHost.Create(s => s.AddCommandHandler<Register, RegisterHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendBatchAsync<Register>([new("new-a"), new("new-b")]);

        Assert.Equal(OperationStatus.Created, result.Status);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_MixedStatuses_ReturnsOkAsync()
    {
        using IHost host = CommandsTestHost.Create(s => s.AddCommandHandler<Register, RegisterHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendBatchAsync<Register>([new("new-a"), new("existing")]);

        Assert.Equal(OperationStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_ItemByItem_AllItemsCreated_ReturnsCreatedAsync()
    {
        using IHost host = CommandsTestHost.Create(s => s.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<IReadOnlyList<Guid>> result = await dispatcher.SendBatchAsync<CreateOrder, Guid>(
            [new("cust-1", 1), new("cust-2", 2)]);

        Assert.Equal(OperationStatus.Created, result.Status);
        Assert.Equal(2, result.Value?.Count);
    }

    [Fact]
    public async Task SendBatchAsync_NoBatchHandler_FansOutAndReturnsSuccessAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("a"), new("b"), new("c")];
        OperationResult result = await dispatcher.SendBatchAsync(batch);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task SendBatchAsync_NoBatchHandler_FailFastOnFirstFailureAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("a"), new(""), new("c")];
        OperationResult result = await dispatcher.SendBatchAsync(batch);

        Assert.True(result.IsFailure);
        Assert.Equal(OperationStatus.BadRequest, result.Status);
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerRegistered_AllValid_RunsHandlerOnFullListAsync()
    {
        var log = new BatchInvocationLog();

        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("a"), new("b"), new("c")];
        OperationResult result = await dispatcher.SendBatchAsync(batch);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, log.Received.Count);
        Assert.Equal(["a", "b", "c"], log.Received.Select(item => item.Name));
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerRegistered_ValidationFails_HandlerNotInvokedAsync()
    {
        var log = new BatchInvocationLog();

        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("ok"), new(""), new("also-ok")];
        OperationResult result = await dispatcher.SendBatchAsync(batch);

        Assert.True(result.IsFailure);
        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem);
        Assert.NotNull(result.Problem.Errors);
        Assert.Contains("commands[1].Name", result.Problem.Errors);
        Assert.Empty(log.Received);
    }

    private sealed class CountingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public int Invocations { get; private set; }
        public int? LastBatchSize { get; private set; }

        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            Invocations++;
            LastBatchSize = context.BatchCommands?.Count;
            await next(context, cancellationToken).ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerRegistered_RunsThroughPipelineOnceAsync()
    {
        var middleware = new CountingMiddleware();
        var log = new BatchInvocationLog();

        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
            s.AddSingleton<IPipelineMiddleware<CommandContext>>(middleware);
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("a"), new("b"), new("c")];
        await dispatcher.SendBatchAsync(batch);

        Assert.Equal(1, middleware.Invocations);
        Assert.Equal(3, middleware.LastBatchSize);
    }

    [Fact]
    public async Task SendBatchAsync_NoBatchHandler_RunsThroughPipelineOnceWithBatchContextAsync()
    {
        // Batch dispatch always runs through the pipeline once — even
        // without a registered batch handler. The router takes care of the
        // per-item iteration internally, so wrapping middleware sees a
        // single batch context covering the whole group.
        var middleware = new CountingMiddleware();

        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddSingleton<IPipelineMiddleware<CommandContext>>(middleware);
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        AddItem[] batch = [new("a"), new("b"), new("c")];
        await dispatcher.SendBatchAsync(batch);

        Assert.Equal(1, middleware.Invocations);
        Assert.Equal(3, middleware.LastBatchSize);
    }

    [Fact]
    public async Task SendBatchAsync_EmptyBatch_ReturnsOkAsync()
    {
        using IHost host = CommandsTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendBatchAsync(Array.Empty<AddItem>());

        Assert.Equal(OperationStatus.Ok, result.Status);
    }
}
