using ArchPillar.Extensions.Commands.Testing;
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
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult<IReadOnlyList<int>> result = await dispatcher.SendBatchAsync<Square, int>([new(1), new(2), new(3)]);

        Assert.True(result.IsSuccess);
        Assert.Equal([1, 4, 9], result.Value);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_BatchHandler_ReturnsItsResultAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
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
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        List<AddItem> callerList = [new("a"), new("b")];

        await dispatcher.SendBatchAsync(callerList);
        callerList.Clear();

        Assert.NotNull(log.LastList);
        Assert.NotSame(callerList, log.LastList);
        Assert.Equal([new AddItem("a"), new AddItem("b")], log.LastList);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_AllItemsCreated_ReturnsCreatedAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Register, RegisterHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendBatchAsync<Register>([new("new-a"), new("new-b")]);

        Assert.Equal(OperationStatus.Created, result.Status);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_MixedStatuses_ReturnsOkAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Register, RegisterHandler>());
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendBatchAsync<Register>([new("new-a"), new("existing")]);

        Assert.Equal(OperationStatus.Ok, result.Status);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_ItemByItem_AllItemsCreated_ReturnsCreatedAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<CreateOrder, Guid, TestCreateOrderHandler>());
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
        using IHost host = CommandTestHost.Create(s =>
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
        using IHost host = CommandTestHost.Create(s =>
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

        using IHost host = CommandTestHost.Create(s =>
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

        using IHost host = CommandTestHost.Create(s =>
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
            await next(context, cancellationToken);
        }
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerRegistered_RunsThroughPipelineOnceAsync()
    {
        var middleware = new CountingMiddleware();
        var log = new BatchInvocationLog();

        using IHost host = CommandTestHost.Create(s =>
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

        using IHost host = CommandTestHost.Create(s =>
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
    public async Task SendBatchAsync_EmptyBatch_ReturnsNotModifiedAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<AddItem, AddItemHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(Array.Empty<AddItem>()));

        Assert.Equal(OperationStatus.NotModified, result.Status);
    }

    [Fact]
    public async Task SendBatchAsync_EmptyBatchWithoutHandler_ReturnsNotModifiedAsync()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(Array.Empty<AddItem>()));

        Assert.Equal(OperationStatus.NotModified, result.Status);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_EmptyBatch_ReturnsNotModifiedWithEmptyListAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());

        OperationResult<IReadOnlyList<int>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<Square, int>([]));

        Assert.Equal(OperationStatus.NotModified, result.Status);
        Assert.Equal([], result.Value);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_EmptyBatchWithoutHandler_ReturnsNotModifiedWithEmptyListAsync()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        OperationResult<IReadOnlyList<int>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<Square, int>([]));

        Assert.Equal(OperationStatus.NotModified, result.Status);
        Assert.Equal([], result.Value);
    }

    // The untyped overload has no result type to build an empty list of: use
    // the typed overload for a typed answer.
    [Fact]
    public async Task SendBatchAsync_EmptyResultBearingBatchUntyped_ReturnsPlainNotModifiedAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(Array.Empty<Square>()));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.NotModified, result.Status);
    }

    [Fact]
    public async Task SendBatchAsync_EmptyBatch_RunsNoMiddlewareAndRecordsNoSpanAsync()
    {
        using var recorder = new CommandActivityRecorder();
        var middleware = new CountingMiddleware();
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddSingleton<IPipelineMiddleware<CommandContext>>(middleware);
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(Array.Empty<AddItem>()));

        Assert.Equal(0, middleware.Invocations);
        Assert.Empty(recorder.For<AddItem>());
    }

    [Fact]
    public async Task SendBatchAsync_EmptyBatchWithBatchHandler_DoesNotCallItAsync()
    {
        var log = new BatchInvocationLog();
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(Array.Empty<AddItem>()));

        Assert.Null(log.LastList);
    }

    [Fact]
    public async Task SendBatchAsync_AllItemsNotModified_ReturnsNotModifiedAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Touch, TouchHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<Touch>([new("a"), new("b")]));

        Assert.Equal(OperationStatus.NotModified, result.Status);
    }

    [Fact]
    public void SendBatchAsync_NullList_ThrowsBeforeReturningATask()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<AddItem, AddItemHandler>());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        Assert.Throws<ArgumentNullException>(() => { _ = dispatcher.SendBatchAsync<AddItem>(null!); });
    }

    private sealed record Touch(string Name) : ICommand;

    private sealed class TouchHandler : CommandHandlerBase<Touch>
    {
        public override Task ValidateAsync(Touch command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Touch command, CancellationToken cancellationToken)
            => NotModified();
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_ValidatesEveryItemBeforeHandlingAnyAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new(""), new("c2"), new("")]));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.Equal(["[1].command.CustomerId", "[3].command.CustomerId"], result.Problem?.Errors?.Keys.Order());
        Assert.Empty(log.Handled);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_KeysFieldErrorsByIndexAsync()
    {
        using IHost host = BuildOrderHost(new OrderLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>([new("c0"), new("")]));

        Assert.NotNull(result.Problem?.Errors);
        Assert.Contains("[1].command.CustomerId", result.Problem.Errors);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_KeysFieldlessErrorsByIndexAloneAsync()
    {
        using IHost host = BuildOrderHost(new OrderLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1"), new("c2") { Denied = true }]));

        Assert.Equal(OperationStatus.Forbidden, result.Status);
        Assert.Equal("forbidden", result.Problem?.Type);
        Assert.Equal("Not authorized.", result.Problem?.Detail);
        Assert.NotNull(result.Problem?.Errors);
        Assert.Equal("Not authorized.", result.Problem.Errors["[2]"][0].Detail);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_ExposesTheErrorsOnContextValidationAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log, services => services.AddPipelineMiddleware<CommandContext, ValidationRecordingMiddleware>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>([new(""), new("c1"), new("")]));

        Assert.Equal(["[0].command.CustomerId", "[2].command.CustomerId"], log.DispatchValidationFields);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_EachValidatorSeesOnlyItsOwnErrorsAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>([new(""), new("c1")]));

        Assert.Equal([false, false], log.ErrorsSeenByValidator);
        Assert.Equal([0, 0], log.EntriesSeenByValidator);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_HandlerFailureCarriesItsIndexAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1"), new("c2") { FailsToHandle = true }, new("c3")]));

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Equal(PlaceOrderHandler.ConflictDetail, result.Problem?.Detail);
        Assert.Equal(2, result.Problem?.Extensions?["index"]);
        Assert.Equal(["c0", "c1", "c2"], log.Handled.Select(order => order.CustomerId));
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_ItemByItem_HandlerFailureCarriesItsIndexAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<ReserveSeat, Guid, ReserveSeatHandler>());

        OperationResult<IReadOnlyList<Guid>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<ReserveSeat, Guid>(
            [new(1), new(2) { Taken = true }]));

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Equal(1, result.Problem?.Extensions?["index"]);
    }

    [Fact]
    public async Task SendBatchAsync_DispatchableList_DispatchesByTheItemsRuntimeTypeAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);
        IReadOnlyList<IDispatchable> jobs = [new PlaceOrder("c0"), new PlaceOrder("c1")];

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(jobs));

        Assert.Equal(OperationStatus.Created, result.Status);
        Assert.Equal(["c0", "c1"], log.Handled.Select(order => order.CustomerId));
    }

    [Fact]
    public async Task SendBatchAsync_ResultBearingDispatchableList_ReturnsTheTypedListAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());
        IReadOnlyList<IDispatchable> squares = [new Square(2), new Square(3)];

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(squares));

        OperationResult<IReadOnlyList<int>> typed = Assert.IsType<OperationResult<IReadOnlyList<int>>>(result);
        Assert.Equal([4, 9], typed.Value);
    }

    [Fact]
    public async Task SendBatchAsync_DispatchableListWithBatchHandler_GivesTheHandlerTypedCommandsAsync()
    {
        var log = new BatchInvocationLog();
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddSingleton(log);
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, TrackingBatchHandler>();
        });
        IReadOnlyList<IDispatchable> items = [new AddItem("a"), new AddItem("b")];

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(items));

        Assert.Equal([new AddItem("a"), new AddItem("b")], log.Received);
    }

    [Fact]
    public void SendBatchAsync_MixedCommandTypes_ThrowsBeforeReturningATask()
    {
        using IHost host = BuildOrderHost(new OrderLog(), s => s.AddCommandHandler<AddItem, AddItemHandler>());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        IReadOnlyList<IDispatchable> mixed = [new PlaceOrder("c0"), new AddItem("x")];

        ArgumentException ex = Assert.Throws<ArgumentException>(() => { _ = dispatcher.SendBatchAsync(mixed); });

        Assert.Equal("commands", ex.ParamName);
        Assert.Contains(typeof(PlaceOrder).FullName!, ex.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(AddItem).FullName!, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendBatchAsync_EmptyDispatchableList_ReturnsNotModifiedAsync()
    {
        using IHost host = BuildOrderHost(new OrderLog());
        IReadOnlyList<IDispatchable> none = [];

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(none));

        Assert.Equal(OperationStatus.NotModified, result.Status);
    }

    // Inheriting commands is discouraged; this pins that a batch is looked up by
    // its items' type, not the list's declared element type.
    [Fact]
    public async Task SendBatchAsync_BaseTypedListOfDerivedCommands_LooksUpTheDerivedTypeAsync()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<BaseNote, BaseNoteHandler>());
        IReadOnlyList<BaseNote> notes = [new DerivedNote("a")];

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(notes));

        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains(typeof(DerivedNote).FullName!, result.Problem?.Detail, StringComparison.Ordinal);
    }

    private record BaseNote(string Title) : ICommand;

    private sealed record DerivedNote(string Title) : BaseNote(Title);

    private sealed class BaseNoteHandler : ICommandHandler<BaseNote>
    {
        public Task<OperationResult> HandleAsync(BaseNote command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_CancelledDuringValidation_StopsBeforeTheNextItemAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0") { CancelsWhenValidated = true }, new("c1")],
            log.Cancellation.Token)));

        Assert.Single(log.ErrorsSeenByValidator);
        Assert.Empty(log.Handled);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_HandlerFailureWithoutProblem_GetsOneWithItsIndexAsync()
    {
        using IHost host = BuildOrderHost(new OrderLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1") { FailsWithoutProblem = true }]));

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Equal(OperationStatus.Conflict.Type(), result.Problem?.Type);
        Assert.Equal(OperationStatus.Conflict.Title(), result.Problem?.Title);
        Assert.Equal(1, result.Problem?.Extensions?["index"]);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_HandlerFailureWithExtensions_KeepsThemAndSetsTheIndexAsync()
    {
        using IHost host = BuildOrderHost(new OrderLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1") { FailsWithExtensions = true }]));

        Assert.Equal("taken", result.Problem?.Extensions?["reason"]);
        Assert.Equal(1, result.Problem?.Extensions?["index"]);
        Assert.Equal(PlaceOrderHandler.ConflictDetail, result.Problem?.Detail);
    }

    [Fact]
    public void SendBatchAsync_NullItem_ThrowsBeforeReturningATask()
    {
        using IHost host = BuildOrderHost(new OrderLog());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        Assert.Throws<ArgumentNullException>(() => { _ = dispatcher.SendBatchAsync<PlaceOrder>([new("c0"), null!]); });
    }

    [Fact]
    public void SendBatchAsyncOfTResult_NullList_ThrowsBeforeReturningATask()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        Assert.Throws<ArgumentNullException>(() => { _ = dispatcher.SendBatchAsync<Square, int>(null!); });
    }

    [Fact]
    public void SendBatchAsyncOfTResult_NullItem_ThrowsBeforeReturningATask()
    {
        using IHost host = CommandTestHost.Create(s => s.AddCommandHandler<Square, int, SquareHandler>());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        Assert.Throws<ArgumentNullException>(() => { _ = dispatcher.SendBatchAsync<Square, int>([new(2), null!]); });
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_CancelledDuringBatch_StopsBeforeTheNextItemAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        await Assert.ThrowsAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0") { CancelsWhenHandled = true }, new("c1")],
            log.Cancellation.Token)));

        Assert.Equal(["c0"], log.Handled.Select(order => order.CustomerId));
    }

    [Fact]
    public async Task SendBatchAsync_ItemValidatorThrows_ReturnsTheExceptionMiddlewaresFailureAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1") { ValidatorThrows = true }]));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<InvalidOperationException>(result.Exception);
        Assert.Empty(log.Handled);
    }

    [Fact]
    public async Task SendBatchAsync_ItemValidatorRecordsASuccessStatus_ReturnsInternalServerErrorAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1") { ValidatorRecordsSuccess = true }]));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<ArgumentException>(result.Exception);
        Assert.Empty(log.Handled);
    }

    [Fact]
    public async Task SendBatchAsync_ItemByItem_HandlerReturnsNull_ReturnsResultMissingWithIndexAsync()
    {
        var log = new OrderLog();
        using IHost host = BuildOrderHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<PlaceOrder>(
            [new("c0"), new("c1") { HandlerReturnsNull = true }, new("c2")]));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_missing", result.Problem?.Type);
        Assert.Contains(nameof(PlaceOrderHandler), result.Problem?.Detail, StringComparison.Ordinal);
        Assert.Equal(1, result.Problem?.Extensions?["index"]);
        Assert.Equal(["c0", "c1"], log.Handled.Select(order => order.CustomerId));
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerReturnsNull_ReturnsResultMissingNamingTheHandlerAsync()
    {
        using IHost host = CommandTestHost.Create(s =>
        {
            s.AddCommandHandler<AddItem, AddItemHandler>();
            s.AddBatchCommandHandler<AddItem, NullReturningBatchHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<AddItem>([new("a"), new("b")]));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_missing", result.Problem?.Type);
        Assert.Contains(nameof(NullReturningBatchHandler), result.Problem?.Detail, StringComparison.Ordinal);
        Assert.Contains("HandleBatchAsync", result.Problem?.Detail, StringComparison.Ordinal);
    }

    private sealed class NullReturningBatchHandler : IBatchCommandHandler<AddItem>
    {
        public Task<OperationResult> HandleBatchAsync(IReadOnlyList<AddItem> commands, CancellationToken cancellationToken)
            => Task.FromResult<OperationResult>(null!);
    }

    private static IHost BuildOrderHost(OrderLog log, Action<IServiceCollection>? configure = null)
    {
        return CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddCommandHandler<PlaceOrder, PlaceOrderHandler>();
            configure?.Invoke(services);
        });
    }

    private sealed record PlaceOrder(string CustomerId) : ICommand
    {
        public bool Denied { get; init; }

        public bool ValidatorThrows { get; init; }

        public bool FailsToHandle { get; init; }

        public bool CancelsWhenHandled { get; init; }

        public bool HandlerReturnsNull { get; init; }

        public bool ValidatorRecordsSuccess { get; init; }

        public bool CancelsWhenValidated { get; init; }

        public bool FailsWithoutProblem { get; init; }

        public bool FailsWithExtensions { get; init; }
    }

    private sealed class PlaceOrderHandler(OrderLog log) : CommandHandlerBase<PlaceOrder>
    {
        public const string ConflictDetail = "The order conflicts with another.";

        public override Task ValidateAsync(PlaceOrder command, IValidationContext context, CancellationToken cancellationToken)
        {
            log.ErrorsSeenByValidator.Add(context.HasErrors);
            log.EntriesSeenByValidator.Add(context.Entries.Count);
            if (command.ValidatorThrows)
            {
                throw new InvalidOperationException("The validator failed.");
            }

            if (command.CancelsWhenValidated)
            {
                log.Cancellation.Cancel();
            }

            if (command.ValidatorRecordsSuccess)
            {
                context.Require(false, OperationStatus.Ok, "fine", "Not a failure.");
            }

            context
                .NotEmpty(command.CustomerId)
                .Authorize(!command.Denied);
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(PlaceOrder command, CancellationToken cancellationToken)
        {
            log.Handled.Add(command);
            if (command.CancelsWhenHandled)
            {
                log.Cancellation.Cancel();
            }

            if (command.FailsToHandle)
            {
                return Conflict(ConflictDetail);
            }

            if (command.HandlerReturnsNull)
            {
                return Task.FromResult<OperationResult>(null!);
            }

            if (command.FailsWithoutProblem)
            {
                return Task.FromResult<OperationResult>(new OperationFailure { Status = OperationStatus.Conflict });
            }

            if (command.FailsWithExtensions)
            {
                return Task.FromResult<OperationResult>(OperationResult.Conflict(
                    ConflictDetail,
                    extensions: new Dictionary<string, object?> { ["reason"] = "taken", ["index"] = "the handler's own" }));
            }

            return Created();
        }
    }

    private sealed class OrderLog
    {
        public List<PlaceOrder> Handled { get; } = [];

        public List<bool> ErrorsSeenByValidator { get; } = [];

        public List<int> EntriesSeenByValidator { get; } = [];

        public List<string?> DispatchValidationFields { get; } = [];

        public CancellationTokenSource Cancellation { get; } = new();
    }

    private sealed class ValidationRecordingMiddleware(OrderLog log) : IPipelineMiddleware<CommandContext>
    {
        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            await next(context, cancellationToken);
            log.DispatchValidationFields.AddRange(context.Validation.Entries.Select(entry => entry.Field));
        }
    }

    private sealed record ReserveSeat(int Seat) : ICommand<Guid>
    {
        public bool Taken { get; init; }
    }

    private sealed class ReserveSeatHandler : CommandHandlerBase<ReserveSeat, Guid>
    {
        public override Task ValidateAsync(ReserveSeat command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<Guid>> HandleAsync(ReserveSeat command, CancellationToken cancellationToken)
        {
            if (command.Taken)
            {
                return Task.FromResult<OperationResult<Guid>>(Conflict($"Seat {command.Seat} is taken."));
            }

            return Created(Guid.NewGuid());
        }
    }

    [Fact]
    public async Task SendBatchAsync_BatchHandlerWithoutValidateAsync_HandlesTheBatchAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<Heartbeat, HeartbeatHandler>();
            services.AddBatchCommandHandler<Heartbeat, HeartbeatBatchHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<Heartbeat>([new(), new()]));

        Assert.Equal(OperationStatus.Accepted, result.Status);
    }

    private sealed record Heartbeat : ICommand;

    private sealed class HeartbeatHandler : ICommandHandler<Heartbeat>
    {
        public Task<OperationResult> HandleAsync(Heartbeat command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    // Implements the interface directly, relying on its no-op ValidateAsync.
    private sealed class HeartbeatBatchHandler : IBatchCommandHandler<Heartbeat>
    {
        public Task<OperationResult> HandleBatchAsync(IReadOnlyList<Heartbeat> commands, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Accepted());
    }
}
