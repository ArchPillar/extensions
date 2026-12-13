using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class ValidateDispatchTests
{
    [Fact]
    public async Task ValidateAsync_ValidCommand_ReturnsOkWithoutHandlingAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Rename("notes")));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateAsync_InvalidCommand_ReturnsTheSendValidationFailureAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult validated = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Rename("")));
        OperationResult sent = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Rename("")));

        Assert.Equal(OperationStatus.BadRequest, validated.Status);
        Assert.Equal(sent.Status, validated.Status);
        Assert.Equal(sent.Problem?.Type, validated.Problem?.Type);
        Assert.Equal(sent.Problem?.Errors?.Keys, validated.Problem?.Errors?.Keys);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateAsync_ResultBearingCommand_ReturnsPlainOkAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Reserve("seat")));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateAsync_UnregisteredCommand_ReturnsHandlerMissingAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Unregistered()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_handler_missing", result.Problem?.Type);
    }

    [Fact]
    public async Task ValidateAsync_ValidatorThrowsOperationException_ReturnsItsFailureAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Rename(RenameHandler.Missing)));

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(RenameHandler.MissingDetail, result.Problem?.Detail);
    }

    [Fact]
    public async Task ValidateAsync_ValidatorThrows_ReturnsInternalServerErrorAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Rename(RenameHandler.Throws)));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public async Task ValidateAsync_UserMiddleware_SeesIsValidateOnlyAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Rename("notes")));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Rename("notes")));

        Assert.Equal([true, false], log.SeenValidateOnly);
    }

    [Fact]
    public async Task SendAsync_StateChangedAfterValidating_ValidatesAgainAndFailsAsync()
    {
        var log = new DispatchLog();
        var seats = new Seats();
        using IHost host = BuildHost(log, services =>
        {
            services.AddSingleton(seats);
            services.AddCommandHandler<Book, BookHandler>();
        });

        OperationResult validated = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new Book("A1")));
        seats.Taken.Add("A1");
        OperationResult sent = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Book("A1")));

        Assert.Equal(OperationStatus.Ok, validated.Status);
        Assert.Equal(OperationStatus.Conflict, sent.Status);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateAsync_NullCommand_ThrowsAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        await Assert.ThrowsAsync<ArgumentNullException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(null!)));
    }

    [Fact]
    public async Task ValidateBatchAsync_WithoutBatchHandler_ReturnsIndexKeyedErrorsAndHandlesNoneAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new(""), new("b"), new("")]));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem?.Errors);
        Assert.Equal(["[0].command.Name", "[2].command.Name"], result.Problem.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateBatchAsync_WithoutBatchHandlerAllValid_ReturnsPlainOkWithoutHandlingAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new("a"), new("b")]));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateBatchAsync_WithBatchHandlerAllValid_ReturnsPlainOkWithoutHandlingAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log, services => services.AddBatchCommandHandler<Reserve, Guid, ReserveBatchHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new("a"), new("b")]));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(1, log.BatchValidated);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateBatchAsync_WithBatchHandlerInvalid_ReturnsItsFailureAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log, services => services.AddBatchCommandHandler<Reserve, Guid, ReserveBatchHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new("a"), new("")]));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem?.Errors);
        Assert.Contains("[1].Name", result.Problem.Errors);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task ValidateBatchAsync_DispatchableList_ValidatesByTheItemsRuntimeTypeAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);
        IReadOnlyList<IDispatchable> jobs = [new Reserve(""), new Reserve("b")];

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync(jobs));

        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.NotNull(result.Problem?.Errors);
        Assert.Contains("[0].command.Name", result.Problem.Errors);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public void ValidateBatchAsync_MixedCommandTypes_ThrowsBeforeReturningATask()
    {
        using IHost host = BuildHost(new DispatchLog());
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        IReadOnlyList<IDispatchable> mixed = [new Reserve("a"), new Rename("b")];

        ArgumentException ex = Assert.Throws<ArgumentException>(() => { _ = dispatcher.ValidateBatchAsync(mixed); });

        Assert.Equal("commands", ex.ParamName);
    }

    [Fact]
    public async Task ValidateBatchAsync_Empty_ReturnsPlainOkWithoutRunningMiddlewaresAsync()
    {
        var log = new DispatchLog();
        using IHost host = BuildHost(log);

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync(Array.Empty<Reserve>()));

        Assert.IsType<OperationResult>(result);
        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Empty(log.SeenValidateOnly);
    }

    [Fact]
    public async Task ValidateBatchAsync_EmptyBatchWithoutHandler_ReturnsOkAsync()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync(Array.Empty<Reserve>()));

        Assert.Equal(OperationStatus.Ok, result.Status);
    }

    [Fact]
    public async Task ValidateBatchAsync_NullList_ThrowsAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        await Assert.ThrowsAsync<ArgumentNullException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(null!)));
    }

    [Fact]
    public async Task ValidateBatchAsync_NullItem_ThrowsAsync()
    {
        using IHost host = BuildHost(new DispatchLog());

        await Assert.ThrowsAsync<ArgumentNullException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new("a"), null!])));
    }

    [Fact]
    public async Task ValidateBatchAsync_Cancelled_ThrowsOperationCanceledAsync()
    {
        using IHost host = BuildHost(new DispatchLog());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<Reserve>(
            [new("a")],
            cancellation.Token)));
    }

    private static IHost BuildHost(DispatchLog log, Action<IServiceCollection>? configure = null)
    {
        return CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddCommandHandler<Rename, RenameHandler>();
            services.AddCommandHandler<Reserve, Guid, ReserveHandler>();
            services.AddPipelineMiddleware<CommandContext, FlagRecordingMiddleware>();
            configure?.Invoke(services);
        });
    }

    private sealed record Rename(string Name) : ICommand;

    private sealed record Reserve(string Name) : ICommand<Guid>;

    private sealed record Unregistered : ICommand;

    private sealed class DispatchLog
    {
        public int Handled { get; set; }

        public int BatchValidated { get; set; }

        public List<bool> SeenValidateOnly { get; } = [];
    }

    private sealed class RenameHandler(DispatchLog log) : CommandHandlerBase<Rename>
    {
        public const string Missing = "missing";
        public const string MissingDetail = "No such name.";
        public const string Throws = "throws";

        public override Task ValidateAsync(Rename command, IValidationContext context, CancellationToken cancellationToken)
        {
            if (command.Name == Missing)
            {
                throw OperationResult.NotFound(MissingDetail);
            }

            if (command.Name == Throws)
            {
                throw new InvalidOperationException("The validator failed.");
            }

            context.NotEmpty(command.Name);
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(Rename command, CancellationToken cancellationToken)
        {
            log.Handled++;
            return NoContent();
        }
    }

    private sealed class ReserveHandler(DispatchLog log) : CommandHandlerBase<Reserve, Guid>
    {
        public override Task ValidateAsync(Reserve command, IValidationContext context, CancellationToken cancellationToken)
        {
            context.NotEmpty(command.Name);
            return Task.CompletedTask;
        }

        public override Task<OperationResult<Guid>> HandleAsync(Reserve command, CancellationToken cancellationToken)
        {
            log.Handled++;
            return Created(Guid.NewGuid());
        }
    }

    private sealed record Book(string Seat) : ICommand;

    // The persisted state the validator reads, changed between the two dispatches.
    private sealed class Seats
    {
        public HashSet<string> Taken { get; } = [];
    }

    private sealed class BookHandler(Seats seats, DispatchLog log) : CommandHandlerBase<Book>
    {
        public override Task ValidateAsync(Book command, IValidationContext context, CancellationToken cancellationToken)
        {
            context.Conflict(!seats.Taken.Contains(command.Seat), "The seat is taken.");
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(Book command, CancellationToken cancellationToken)
        {
            seats.Taken.Add(command.Seat);
            log.Handled++;
            return NoContent();
        }
    }

    private sealed class ReserveBatchHandler(DispatchLog log) : IBatchCommandHandler<Reserve, Guid>
    {
        public Task ValidateAsync(IReadOnlyList<Reserve> commands, IValidationContext validation, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commands);
            ArgumentNullException.ThrowIfNull(validation);

            log.BatchValidated++;
            for (var i = 0; i < commands.Count; i++)
            {
                if (commands[i].Name.Length == 0)
                {
                    validation.AddError($"[{i}].Name", new OperationError("required", "Name is required.", OperationStatus.BadRequest));
                }
            }

            return Task.CompletedTask;
        }

        public Task<OperationResult<IReadOnlyList<Guid>>> HandleBatchAsync(IReadOnlyList<Reserve> commands, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commands);

            log.Handled++;
            return OperationResult.Created<IReadOnlyList<Guid>>([.. commands.Select(_ => Guid.NewGuid())]);
        }
    }

    private sealed class FlagRecordingMiddleware(DispatchLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            log.SeenValidateOnly.Add(context.IsValidateOnly);
            return next(context, cancellationToken);
        }
    }
}
