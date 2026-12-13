using System.Diagnostics;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Middlewares;

public class DispatchValidationMiddlewareTests
{
    [Fact]
    public async Task SendAsync_NoHandlerRegistered_ReturnsHandlerMissingAsync()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Unregistered()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains(typeof(Unregistered).FullName!, result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_NoHandlerRegistered_SkipsUserMiddlewaresAsync()
    {
        var log = new DispatchLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, CountingMiddleware>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Unregistered()));

        Assert.Equal(0, log.MiddlewareCalls);
    }

    [Fact]
    public async Task SendAsync_NoHandlerRegistered_IsRecordedOnTheSpanAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(_ => { });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Unregistered()));

        Activity span = Assert.Single(recorder.For<Unregistered>());
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(500, span.GetTagItem(CommandTelemetry.StatusTag));
        Assert.Contains("Register one with AddCommandHandler", span.StatusDescription);
    }

    [Fact]
    public async Task SendAsync_OnlyBatchHandlerRegistered_SaysTheCommandHandlerIsRequiredAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddBatchCommandHandler<AddItem, AddItemBatchHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new AddItem("a")));

        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains("batch handler", result.Problem?.Detail);
        Assert.Contains("ICommandHandler<AddItem>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendBatchAsync_OnlyBatchHandlerRegistered_SaysTheCommandHandlerIsRequiredAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddBatchCommandHandler<AddItem, AddItemBatchHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<AddItem>([new("a")]));

        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains("batch handler", result.Problem?.Detail);
        Assert.Contains("ICommandHandler<AddItem>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_OnlyBatchHandlerRegistered_NamesTheResultBearingCommandHandlerAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddBatchCommandHandler<CreateThing, Guid, CreateThingBatchHandler>());

        OperationResult<IReadOnlyList<Guid>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<CreateThing, Guid>([new()]));

        Assert.Equal("command_handler_missing", result.Problem?.Type);
        Assert.Contains("ICommandHandler<CreateThing, Guid>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_MiddlewareEndsWithoutResult_ReturnsResultMissingAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, NoResultMiddleware>();
            services.AddCommandHandler<Ping, PingHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Ping()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_missing", result.Problem?.Type);
        Assert.Contains(typeof(Ping).FullName!, result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsyncOfTResult_MiddlewareSetsUntypedResult_ReturnsResultTypeMismatchAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, UntypedSuccessMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateThing()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.Equal("command_result_type_mismatch", result.Problem?.Type);
        Assert.Contains("OperationResult<Guid>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_MiddlewareSetsWrongResult_ReturnsResultTypeMismatchAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, UntypedSuccessMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<IReadOnlyList<Guid>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<CreateThing, Guid>([new()]));

        Assert.Equal("command_result_type_mismatch", result.Problem?.Type);
        Assert.Contains("OperationResult<IReadOnlyList<Guid>>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsyncOfTResult_MismatchOnAResultNestedInAGenericType_NamesItAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, UntypedSuccessMiddleware>();
            services.AddCommandHandler<FetchBoxItem, Box<int>.Item, FetchBoxItemHandler>();
        });

        OperationResult<Box<int>.Item> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FetchBoxItem()));

        Assert.Equal("command_result_type_mismatch", result.Problem?.Type);
        Assert.Contains("OperationResult<Item>", result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsyncOfTResult_InnerMiddlewareSetsWrongTypedSuccess_OuterMiddlewareRollsBackAsync()
    {
        var log = new DispatchLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, TransactionLikeMiddleware>();
            services.AddPipelineMiddleware<CommandContext, UntypedSuccessMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateThing()));

        Assert.Equal("command_result_type_mismatch", result.Problem?.Type);
        Assert.Equal(["rollback"], log.TransactionOutcomes);
    }

    [Fact]
    public async Task SendAsyncOfTResult_MiddlewareSetsTypedSuccess_PassesItThroughAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, TypedSuccessMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateThing()));

        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal(TypedSuccessMiddleware.Id, result.Value);
    }

    [Fact]
    public async Task SendBatchAsyncOfTResult_MiddlewareSetsTypedSuccess_PassesItThroughAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, TypedSuccessMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<IReadOnlyList<Guid>> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<CreateThing, Guid>([new()]));

        Assert.Equal(OperationStatus.Ok, result.Status);
        Assert.Equal([TypedSuccessMiddleware.Id], result.Value);
    }

    [Fact]
    public async Task SendAsyncOfTResult_MiddlewareShortCircuitsWithFailure_PassesItThroughAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, ForbiddingMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateThing()));

        Assert.Equal(OperationStatus.Forbidden, result.Status);
        Assert.Equal(ForbiddingMiddleware.Detail, result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsyncOfTResult_MiddlewareSetsPlainFailureResult_PassesItThroughAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, PlainForbiddenMiddleware>();
            services.AddCommandHandler<CreateThing, Guid, CreateThingHandler>();
        });

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CreateThing()));

        Assert.Equal(OperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SendAsyncOfTResult_HandlerReturnsFailure_PassesItThroughAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<FindThing, Guid, FindThingHandler>());

        OperationResult<Guid> result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FindThing()));

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(FindThingHandler.Detail, result.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_RetryMiddlewareCallsNextTwice_ReturnsTheSecondResultAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddPipelineMiddleware<CommandContext, RetryOnceMiddleware>();
            services.AddCommandHandler<Flaky, FlakyHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Flaky()));

        Assert.Equal(OperationStatus.NoContent, result.Status);
    }

    [Fact]
    public async Task SendAsync_RetryAfterAValidationFailure_KeepsTheErrorsAndSkipsTheHandlerAsync()
    {
        var log = new DispatchLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, RetryOnFailureMiddleware>();
            services.AddCommandHandler<Hesitant, HesitantHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Hesitant()));

        // The second validation adds nothing, yet the first run's error still fails the dispatch.
        Assert.Equal(2, log.Validations);
        Assert.Equal(OperationStatus.BadRequest, result.Status);
        Assert.Equal(0, log.Handled);
    }

    [Fact]
    public async Task SendAsync_HandlerDispatchesNestedCommand_RunsTheUserMiddlewaresForBothAsync()
    {
        var log = new DispatchLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddPipelineMiddleware<CommandContext, CommandTypeRecordingMiddleware>();
            services.AddCommandHandler<Outer, OuterHandler>();
            services.AddCommandHandler<Inner, InnerHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Outer()));

        Assert.Equal([typeof(Outer), typeof(Inner)], log.CommandTypes);
    }

    [Fact]
    public async Task SendAsync_HandlerDispatchesNestedCommand_BothSucceedWithTheirOwnSpansAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<Outer, OuterHandler>();
            services.AddCommandHandler<Inner, InnerHandler>();
        });

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Outer()));

        Assert.Equal(OperationStatus.Accepted, result.Status);
        Activity outer = Assert.Single(recorder.For<Outer>());
        Activity inner = Assert.Single(recorder.For<Inner>());
        Assert.Equal(outer.SpanId, inner.ParentSpanId);
        Assert.Equal(ActivityStatusCode.Unset, outer.Status);
        Assert.Equal(ActivityStatusCode.Unset, inner.Status);
    }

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
    public async Task SendAsync_DispatchCancelled_PropagatesTheCancellationAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Cancelled, CancelledHandler>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Cancelled(), cancellation.Token)));
    }

    // An HttpClient timeout throws a TaskCanceledException without the dispatch being cancelled.
    [Fact]
    public async Task SendAsync_HandlerTimesOut_ReturnsInternalServerErrorAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TimesOut, TimesOutHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TimesOut()));

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<TaskCanceledException>(result.Exception);
    }

    private sealed record Unregistered : ICommand;

    private sealed record Ping : ICommand;

    private sealed class PingHandler : CommandHandlerBase<Ping>
    {
        public override Task ValidateAsync(Ping command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Ping command, CancellationToken cancellationToken)
            => NoContent();
    }

    private sealed record AddItem(string Name) : ICommand;

    private sealed class AddItemBatchHandler : IBatchCommandHandler<AddItem>
    {
        public Task<OperationResult> HandleBatchAsync(IReadOnlyList<AddItem> commands, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed record CreateThing : ICommand<Guid>;

    private sealed class CreateThingHandler : CommandHandlerBase<CreateThing, Guid>
    {
        public override Task ValidateAsync(CreateThing command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<Guid>> HandleAsync(CreateThing command, CancellationToken cancellationToken)
            => Created(Guid.NewGuid());
    }

    private sealed class CreateThingBatchHandler : IBatchCommandHandler<CreateThing, Guid>
    {
        public Task ValidateAsync(IReadOnlyList<CreateThing> commands, IValidationContext validation, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task<OperationResult<IReadOnlyList<Guid>>> HandleBatchAsync(IReadOnlyList<CreateThing> commands, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Created<IReadOnlyList<Guid>>([Guid.NewGuid()]));
    }

    private sealed record FindThing : ICommand<Guid>;

    private sealed class FindThingHandler : CommandHandlerBase<FindThing, Guid>
    {
        public const string Detail = "No thing matches.";

        public override Task ValidateAsync(FindThing command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult<Guid>> HandleAsync(FindThing command, CancellationToken cancellationToken)
            => Task.FromResult<OperationResult<Guid>>(NotFound(Detail));
    }

    private sealed record Flaky : ICommand;

    // Scoped, so the retried dispatch resolves the same instance.
    private sealed class FlakyHandler : CommandHandlerBase<Flaky>
    {
        private int _calls;

        public override Task ValidateAsync(Flaky command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Flaky command, CancellationToken cancellationToken)
        {
            _calls++;
            if (_calls == 1)
            {
                throw new InvalidOperationException("The first call fails.");
            }

            return NoContent();
        }
    }

    private sealed record Hesitant : ICommand;

    // Its validation fails only on the first call.
    private sealed class HesitantHandler(DispatchLog log) : CommandHandlerBase<Hesitant>
    {
        public override Task ValidateAsync(Hesitant command, IValidationContext context, CancellationToken cancellationToken)
        {
            log.Validations++;
            context.Must(log.Validations > 1, "not_yet", "The first validation fails.", "attempt");
            return Task.CompletedTask;
        }

        public override Task<OperationResult> HandleAsync(Hesitant command, CancellationToken cancellationToken)
        {
            log.Handled++;
            return NoContent();
        }
    }

    private sealed record Outer : ICommand;

    private sealed record Inner : ICommand;

    private sealed class OuterHandler(ICommandDispatcher dispatcher) : CommandHandlerBase<Outer>
    {
        public override Task ValidateAsync(Outer command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Outer command, CancellationToken cancellationToken)
            => dispatcher.SendAsync(new Inner(), cancellationToken);
    }

    private sealed class InnerHandler : CommandHandlerBase<Inner>
    {
        public override Task ValidateAsync(Inner command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(Inner command, CancellationToken cancellationToken)
            => Accepted();
    }

    // Its Item is generic through Box (it carries Box's type argument) but has
    // no backtick arity of its own.
    private sealed class Box<T>
    {
        public sealed class Item
        {
            public T? Content { get; init; }
        }
    }

    private sealed record FetchBoxItem : ICommand<Box<int>.Item>;

    private sealed class FetchBoxItemHandler : ICommandHandler<FetchBoxItem, Box<int>.Item>
    {
        public Task<OperationResult<Box<int>.Item>> HandleAsync(FetchBoxItem command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Ok(new Box<int>.Item { Content = 1 }));
    }

    private sealed class DispatchLog
    {
        public int MiddlewareCalls { get; set; }

        public int Validations { get; set; }

        public int Handled { get; set; }

        public List<string> TransactionOutcomes { get; } = [];

        public List<Type> CommandTypes { get; } = [];
    }

    // Commits on a successful result, rolls back on a failure or an exception,
    // the way a transaction middleware decides.
    private sealed class TransactionLikeMiddleware(DispatchLog log) : IPipelineMiddleware<CommandContext>
    {
        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            try
            {
                await next(context, cancellationToken);
            }
            catch
            {
                log.TransactionOutcomes.Add("rollback");
                throw;
            }

            log.TransactionOutcomes.Add(context.Result is { IsSuccess: true } ? "commit" : "rollback");
        }
    }

    private sealed class TypedSuccessMiddleware : IPipelineMiddleware<CommandContext>
    {
        public static readonly Guid Id = new("6f1c2b3a-0000-4000-8000-000000000001");

        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            if (context.IsBatch)
            {
                context.Result = OperationResult.Ok<IReadOnlyList<Guid>>([Id]);
            }
            else
            {
                context.Result = OperationResult.Ok(Id);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class CountingMiddleware(DispatchLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.MiddlewareCalls++;
            return next(context, cancellationToken);
        }
    }

    private sealed class CommandTypeRecordingMiddleware(DispatchLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.CommandTypes.Add(context.CommandType);
            return next(context, cancellationToken);
        }
    }

    // Retries a failed result, which the guide advises against: a validation failure is not transient.
    private sealed class RetryOnFailureMiddleware : IPipelineMiddleware<CommandContext>
    {
        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            await next(context, cancellationToken);
            if (context.Result is { IsFailure: true })
            {
                await next(context, cancellationToken);
            }
        }
    }

    private sealed class NoResultMiddleware : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class UntypedSuccessMiddleware : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            context.Result = OperationResult.Ok();
            return Task.CompletedTask;
        }
    }

    private sealed class ForbiddingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public const string Detail = "Only admins may dispatch this.";

        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            context.Result = OperationResult.Forbidden(Detail);
            return Task.CompletedTask;
        }
    }

    private sealed class PlainForbiddenMiddleware : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            context.Result = new OperationResult { Status = OperationStatus.Forbidden };
            return Task.CompletedTask;
        }
    }

    private sealed class RetryOnceMiddleware : IPipelineMiddleware<CommandContext>
    {
        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            try
            {
                await next(context, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                await next(context, cancellationToken);
            }
        }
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
        {
            cancellationToken.ThrowIfCancellationRequested();
            return NoContent();
        }
    }

    private sealed record TimesOut : ICommand;

    private sealed class TimesOutHandler : CommandHandlerBase<TimesOut>
    {
        public override Task ValidateAsync(TimesOut command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(TimesOut command, CancellationToken cancellationToken)
            => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
    }
}
