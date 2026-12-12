using System.Diagnostics;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace ArchPillar.Extensions.Commands.Middlewares;

public class CommandTelemetryMiddlewareTests
{
    [Fact]
    public async Task Dispatch_WithListener_StartsActivityForCommandAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        Activity activity = Assert.Single(recorder.For<TelemetryProbe>());
        Assert.Equal("Commands.TelemetryProbe", activity.DisplayName);
        Assert.Equal(typeof(TelemetryProbe).FullName, activity.GetTagItem(CommandTelemetry.CommandTypeTag));
    }

    [Fact]
    public async Task ValidateAsync_TagsTheSpanValidateOnlyAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new TelemetryProbe()));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        IReadOnlyList<Activity> activities = recorder.For<TelemetryProbe>();
        Assert.Equal(2, activities.Count);
        Assert.True(activities[0].GetTagItem(CommandTelemetry.ValidateOnlyTag) is true);
        Assert.Null(activities[1].GetTagItem(CommandTelemetry.ValidateOnlyTag));
    }

    [Fact]
    public async Task SendBatchAsync_DispatchableList_NamesTheSpanAfterTheItemsTypeAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        IReadOnlyList<IDispatchable> probes = [new TelemetryProbe(), new TelemetryProbe()];

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync(probes));

        Activity activity = Assert.Single(recorder.For<TelemetryProbe>());
        Assert.Equal("Commands.TelemetryProbe", activity.DisplayName);
    }

    [Fact]
    public async Task SendAsync_TwoDispatches_ReuseTheSpanNameAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        IReadOnlyList<Activity> activities = recorder.For<TelemetryProbe>();
        Assert.Equal(2, activities.Count);
        Assert.Equal("Commands.TelemetryProbe", activities[0].OperationName);
        Assert.Same(activities[0].OperationName, activities[1].OperationName);
    }

    [Fact]
    public async Task SendAsync_MissingHandler_RecordsAnErrorSpanNamedAfterTheCommandAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(_ => { });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        Activity activity = Assert.Single(recorder.For<TelemetryProbe>());
        Assert.Equal("Commands.TelemetryProbe", activity.DisplayName);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal((int)OperationStatus.InternalServerError, activity.GetTagItem(CommandTelemetry.StatusTag));
    }

    [Fact]
    public async Task Dispatch_NoListener_SucceedsAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Dispatch_HandlerReturnsFailure_ActivityRecordsErrorStatusAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<FailingProbe, FailingProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FailingProbe()));

        Activity activity = Assert.Single(recorder.For<FailingProbe>());
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal((int)OperationStatus.Conflict, activity.GetTagItem(CommandTelemetry.StatusTag));
    }

    [Fact]
    public async Task Dispatch_HandlerThrowsOperationException_ActivityRecordsErrorStatusAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<ThrowingProbe, ThrowingProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new ThrowingProbe()));

        Activity activity = Assert.Single(recorder.For<ThrowingProbe>());
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Fact]
    public async Task SendAsync_HandlerReturnsNotModified_LeavesTheSpanStatusUnsetAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<UnchangedProbe, UnchangedProbeHandler>());

        OperationResult result = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new UnchangedProbe()));

        Assert.Equal(OperationStatus.NotModified, result.Status);
        Activity activity = Assert.Single(recorder.For<UnchangedProbe>());
        Assert.Equal(ActivityStatusCode.Unset, activity.Status);
    }

    [Fact]
    public async Task SendAsync_DebugEnabled_LogsTheDispatchWithItsStatusAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal(LogLevel.Debug, record.Level);
        Assert.Equal(1, record.Id.Id);
        Assert.Equal(typeof(TelemetryProbe).FullName, record.GetStructuredStateValue("CommandType"));
        Assert.Equal("command", record.GetStructuredStateValue("DispatchKind"));
        Assert.Equal(nameof(OperationStatus.NoContent), record.GetStructuredStateValue("Status"));
    }

    [Fact]
    public async Task ValidateBatchAsync_DebugEnabled_LogsTheBatchValidationKindAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<TelemetryProbe>([new(), new()]));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal("batch validation", record.GetStructuredStateValue("DispatchKind"));
    }

    [Fact]
    public async Task SendAsync_HandlerThrows_LogsTheExceptionAtErrorAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<CrashingProbe, CrashingProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CrashingProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host), log => log.Level == LogLevel.Error);
        Assert.Equal(2, record.Id.Id);
        InvalidOperationException exception = Assert.IsType<InvalidOperationException>(record.Exception);
        Assert.Equal(CrashingProbeHandler.Message, exception.Message);
        Assert.Equal(nameof(OperationStatus.InternalServerError), record.GetStructuredStateValue("Status"));
    }

    [Fact]
    public async Task SendAsync_MiddlewareThrowsBeforeNext_LogsTheExceptionOnceAtErrorAsync()
    {
        using IHost host = CreateLoggingHost(services =>
        {
            services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>();
            services.AddPipelineMiddleware<CommandContext, ThrowingMiddleware>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host), log => log.Level == LogLevel.Error);
        InvalidOperationException exception = Assert.IsType<InvalidOperationException>(record.Exception);
        Assert.Equal(ThrowingMiddleware.Message, exception.Message);
    }

    [Fact]
    public async Task SendAsync_NoHandler_LogsAnErrorWithoutAnExceptionAsync()
    {
        using IHost host = CreateLoggingHost(_ => { });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host), log => log.Level == LogLevel.Error);
        Assert.Null(record.Exception);
        Assert.Equal(nameof(OperationStatus.InternalServerError), record.GetStructuredStateValue("Status"));
    }

    [Fact]
    public async Task SendAsync_HandlerReturnsAClientError_LogsOnlyTheDebugLineAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<FailingProbe, FailingProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FailingProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal(LogLevel.Debug, record.Level);
        Assert.Equal(nameof(OperationStatus.Conflict), record.GetStructuredStateValue("Status"));
    }

    [Fact]
    public async Task SendAsync_DispatchCancelled_LogsNothingAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<CancelledProbe, CancelledProbeHandler>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CancelledProbe(), cancellation.Token)));

        Assert.Empty(CommandLogs(host));
    }

    [Fact]
    public async Task SendAsync_DispatchCancelled_RecordsTheExceptionOnTheSpanAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CancelledProbe, CancelledProbeHandler>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CancelledProbe(), cancellation.Token)));

        Activity activity = Assert.Single(recorder.For<CancelledProbe>());
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        ActivityEvent exceptionEvent = Assert.Single(activity.Events, activityEvent => activityEvent.Name == "exception");
        Assert.DoesNotContain(exceptionEvent.Tags, tag => tag.Key == "exception.escaped");
    }

    [Fact]
    public async Task SendAsync_HandlerThrows_RecordsTheExceptionOnTheSpanAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CrashingProbe, CrashingProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CrashingProbe()));

        Activity activity = Assert.Single(recorder.For<CrashingProbe>());
        ActivityEvent exceptionEvent = Assert.Single(activity.Events, activityEvent => activityEvent.Name == "exception");
        Assert.Contains(exceptionEvent.Tags, tag => tag.Key == "exception.type" && Equals(tag.Value, typeof(InvalidOperationException).FullName));
    }

    private static IHost CreateLoggingHost(Action<IServiceCollection> configure)
        => CommandTestHost.Create(services =>
        {
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug).AddFakeLogging());
            configure(services);
        });

    private static List<FakeLogRecord> CommandLogs(IHost host)
        => [.. host.Services.GetFakeLogCollector().GetSnapshot().Where(record => record.Category == CommandTelemetry.Name)];

    private sealed record UnchangedProbe : ICommand;

    private sealed class UnchangedProbeHandler : CommandHandlerBase<UnchangedProbe>
    {
        public override Task ValidateAsync(UnchangedProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(UnchangedProbe command, CancellationToken cancellationToken)
            => NotModified();
    }

    private sealed record TelemetryProbe : ICommand;

    private sealed class TelemetryProbeHandler : CommandHandlerBase<TelemetryProbe>
    {
        public override Task ValidateAsync(TelemetryProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(TelemetryProbe command, CancellationToken cancellationToken)
            => NoContent();
    }

    private sealed record FailingProbe : ICommand;

    private sealed class FailingProbeHandler : CommandHandlerBase<FailingProbe>
    {
        public override Task ValidateAsync(FailingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(FailingProbe command, CancellationToken cancellationToken)
            => Conflict("Probe is conflicted.");
    }

    private sealed record ThrowingProbe : ICommand;

    private sealed class ThrowingProbeHandler : CommandHandlerBase<ThrowingProbe>
    {
        public override Task ValidateAsync(ThrowingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(ThrowingProbe command, CancellationToken cancellationToken)
            => throw OperationResult.NotFound("Probe missing.");
    }

    private sealed record CrashingProbe : ICommand;

    private sealed class CrashingProbeHandler : CommandHandlerBase<CrashingProbe>
    {
        public const string Message = "Probe crashed.";

        public override Task ValidateAsync(CrashingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CrashingProbe command, CancellationToken cancellationToken)
            => throw new InvalidOperationException(Message);
    }

    private sealed record CancelledProbe : ICommand;

    private sealed class CancelledProbeHandler : CommandHandlerBase<CancelledProbe>
    {
        public override Task ValidateAsync(CancelledProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CancelledProbe command, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return NoContent();
        }
    }

    private sealed class ThrowingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public const string Message = "Middleware failed.";

        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException(Message);
    }
}
