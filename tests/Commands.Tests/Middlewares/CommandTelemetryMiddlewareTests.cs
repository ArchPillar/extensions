using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
    public async Task SendBatchAsync_TagsTheSpanWithTheBatchSizeAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<TelemetryProbe>([new(), new(), new()]));

        Activity activity = Assert.Single(recorder.For<TelemetryProbe>());
        Assert.Equal(3, activity.GetTagItem(CommandTelemetry.BatchSizeTag));
    }

    [Fact]
    public async Task ActivitySource_HostWithAnotherTracedPipeline_CarriesOnlyCommandDispatchesAsync()
    {
        using var commandsSource = new SourceRecorder(CommandTelemetry.Name);
        using var pipelinesSource = new SourceRecorder(PipelineActivitySource.Name);
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>();
            services.AddPipeline<OtherContext, OtherHandler>();
            services.AddPipelineTelemetry<OtherContext>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Pipeline<OtherContext>>().ExecuteAsync(new OtherContext());
        }

        Assert.Contains("Commands.TelemetryProbe", commandsSource.OperationNames);
        Assert.Contains(OtherContext.Operation, pipelinesSource.OperationNames);
        Assert.DoesNotContain(OtherContext.Operation, commandsSource.OperationNames);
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
    public async Task SendBatchAsync_DebugEnabled_LogsTheBatchKindAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<TelemetryProbe>([new(), new()]));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal("batch", record.GetStructuredStateValue("DispatchKind"));
    }

    [Fact]
    public async Task ValidateAsync_DebugEnabled_LogsTheValidationKindAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new TelemetryProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal("validation", record.GetStructuredStateValue("DispatchKind"));
    }

    [Fact]
    public async Task SendAsync_DebugDisabled_ChecksTheLevelOnceAndWritesNothingAsync()
    {
        using var provider = new DisabledLevelsLoggerProvider();
        using IHost host = CommandTestHost.Create(services =>
        {
            // The factory lets Debug through, so the provider's logger decides, as a provider with its own levels does.
            services.AddLogging(logging => logging.ClearProviders().SetMinimumLevel(LogLevel.Debug).AddProvider(provider));
            services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>();
        });

        // A listener on the duration makes the dispatch time itself, so it reaches the Debug log method.
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal(1, provider.Checks);
        Assert.Equal(0, provider.Writes);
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
    public async Task SendAsync_NestedDispatchThrows_LogsTheStackTraceOnceAsync()
    {
        using IHost host = CreateLoggingHost(services =>
        {
            services.AddCommandHandler<CrashNestingProbe, CrashNestingProbeHandler>();
            services.AddCommandHandler<CrashingProbe, CrashingProbeHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CrashNestingProbe()));

        // Both dispatches fail with the same exception; the inner one ends first.
        Assert.Collection(
            CommandLogs(host).Where(log => log.Level == LogLevel.Error),
            inner => Assert.IsType<InvalidOperationException>(inner.Exception),
            outer =>
            {
                Assert.Equal(typeof(CrashNestingProbe).FullName, outer.GetStructuredStateValue("CommandType"));
                Assert.Null(outer.Exception);
            });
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
    public async Task SendAsync_DispatchCancelled_LogsTheAbortAtDebugAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<CancelledProbe, CancelledProbeHandler>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CancelledProbe(), cancellation.Token)));

        FakeLogRecord record = Assert.Single(CommandLogs(host));
        Assert.Equal(LogLevel.Debug, record.Level);
        Assert.Equal(3, record.Id.Id);
        Assert.Equal(typeof(CancelledProbe).FullName, record.GetStructuredStateValue("CommandType"));
        Assert.Equal("command", record.GetStructuredStateValue("DispatchKind"));
        Assert.Equal(typeof(OperationCanceledException).FullName, record.GetStructuredStateValue("ErrorType"));
        Assert.Null(record.Exception);
    }

    [Fact]
    public async Task SendAsync_ServerErrorWithoutAProblem_LogsTheStatusAsTheDetailAsync()
    {
        using IHost host = CreateLoggingHost(services => services.AddCommandHandler<BareServerErrorProbe, BareServerErrorProbeHandler>());

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new BareServerErrorProbe()));

        FakeLogRecord record = Assert.Single(CommandLogs(host), log => log.Level == LogLevel.Error);
        Assert.Equal(nameof(OperationStatus.InternalServerError), record.GetStructuredStateValue("Detail"));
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
        Assert.Contains(exceptionEvent.Tags, tag => tag.Key == "exception.message" && Equals(tag.Value, CrashingProbeHandler.Message));
        Assert.Contains(exceptionEvent.Tags, tag => tag.Key == "exception.stacktrace" && tag.Value is string { Length: > 0 });
    }

    [Fact]
    public async Task SendAsync_WithAndWithoutListeners_ReturnsTheSameResultAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<FailingProbe, FailingProbeHandler>());
        OperationResult unobserved = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FailingProbe()));

        using var recorder = new CommandActivityRecorder();
        using MetricCollector<double> collector = DurationCollector(host);
        OperationResult observed = await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new FailingProbe()));

        Assert.Single(recorder.For<FailingProbe>());
        Assert.Equal(unobserved.Status, observed.Status);
        Assert.Equal(unobserved.Problem?.Type, observed.Problem?.Type);
        Assert.Equal(unobserved.Problem?.Detail, observed.Problem?.Detail);
    }

    [Fact]
    public async Task SendAsync_RecordsTheDurationTaggedWithTypeStatusAndKindAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.True(measurement.Value >= 0);
        Assert.Equal(typeof(TelemetryProbe).FullName, measurement.Tags[CommandTelemetry.CommandTypeTag]);
        Assert.Equal((int)OperationStatus.NoContent, measurement.Tags[CommandTelemetry.StatusTag]);
        Assert.Equal("command", measurement.Tags[CommandTelemetry.DispatchKindTag]);
    }

    [Fact]
    public async Task ValidateAsync_TagsTheMeasurementAsAValidationAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateAsync(new TelemetryProbe()));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal("validation", measurement.Tags[CommandTelemetry.DispatchKindTag]);
    }

    [Fact]
    public async Task ValidateBatchAsync_TagsTheMeasurementAsABatchValidationAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.ValidateBatchAsync<TelemetryProbe>([new(), new()]));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal("batch validation", measurement.Tags[CommandTelemetry.DispatchKindTag]);
    }

    [Fact]
    public async Task SendBatchAsync_RecordsOneMeasurementTaggedAsABatchAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendBatchAsync<TelemetryProbe>([new(), new()]));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal("batch", measurement.Tags[CommandTelemetry.DispatchKindTag]);
    }

    [Fact]
    public async Task SendAsync_StatusOutsideTheEnum_TagsItsNumberAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<OddStatusProbe, OddStatusProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new OddStatusProbe()));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal(OddStatusProbeHandler.Status, measurement.Tags[CommandTelemetry.StatusTag]);
    }

    [Fact]
    public async Task SendAsync_DispatchCancelled_RecordsTheDurationTaggedWithTheErrorTypeAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CancelledProbe, CancelledProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CancelledProbe(), cancellation.Token)));

        CollectedMeasurement<double> measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal(typeof(CancelledProbe).FullName, measurement.Tags[CommandTelemetry.CommandTypeTag]);
        Assert.Equal(typeof(OperationCanceledException).FullName, measurement.Tags[CommandTelemetry.ErrorTypeTag]);
        Assert.Equal("command", measurement.Tags[CommandTelemetry.DispatchKindTag]);
        Assert.False(measurement.Tags.ContainsKey(CommandTelemetry.StatusTag));
    }

    [Fact]
    public async Task SendAsync_NestedDispatch_RecordsOneMeasurementPerDispatchAsync()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<NestingProbe, NestingProbeHandler>();
            services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>();
        });
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new NestingProbe()));

        // The inner dispatch ends first, so it is recorded first.
        string?[] expected = [typeof(TelemetryProbe).FullName, typeof(NestingProbe).FullName];
        string?[] recorded = [.. collector.GetMeasurementSnapshot().Select(measurement => (string?)measurement.Tags[CommandTelemetry.CommandTypeTag])];
        Assert.Equal(expected, recorded);
    }

    [Fact]
    public async Task DispatchDuration_IsInSecondsWithRequestDurationBucketsAsync()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
        using MetricCollector<double> collector = DurationCollector(host);

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new TelemetryProbe()));

        Histogram<double> histogram = Assert.IsType<Histogram<double>>(collector.Instrument);
        Assert.Equal("s", histogram.Unit);
        double[] expected = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];
        Assert.Equal(expected, histogram.Advice?.HistogramBucketBoundaries);
    }

    private static MetricCollector<double> DurationCollector(IHost host)
        => new(host.Services.GetRequiredService<IMeterFactory>(), CommandTelemetry.Name, CommandTelemetry.DispatchDuration);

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

    private sealed record OddStatusProbe : ICommand;

    private sealed class OddStatusProbeHandler : CommandHandlerBase<OddStatusProbe>
    {
        public const int Status = 599;

        public override Task ValidateAsync(OddStatusProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(OddStatusProbe command, CancellationToken cancellationToken)
            => Task.FromResult(new OperationResult { Status = (OperationStatus)Status });
    }

    private sealed record BareServerErrorProbe : ICommand;

    private sealed class BareServerErrorProbeHandler : CommandHandlerBase<BareServerErrorProbe>
    {
        public override Task ValidateAsync(BareServerErrorProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(BareServerErrorProbe command, CancellationToken cancellationToken)
            => Task.FromResult(new OperationResult { Status = OperationStatus.InternalServerError });
    }

    private sealed record NestingProbe : ICommand;

    private sealed class NestingProbeHandler(ICommandDispatcher dispatcher) : CommandHandlerBase<NestingProbe>
    {
        public override Task ValidateAsync(NestingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(NestingProbe command, CancellationToken cancellationToken)
            => dispatcher.SendAsync(new TelemetryProbe(), cancellationToken);
    }

    private sealed record CrashNestingProbe : ICommand;

    private sealed class CrashNestingProbeHandler(ICommandDispatcher dispatcher) : CommandHandlerBase<CrashNestingProbe>
    {
        public override Task ValidateAsync(CrashNestingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CrashNestingProbe command, CancellationToken cancellationToken)
            => dispatcher.SendAsync(new CrashingProbe(), cancellationToken);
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

    // The context of a pipeline other than the command pipeline, traced by the Pipelines ActivityMiddleware.
    private sealed class OtherContext : IPipelineContext
    {
        public const string Operation = "OtherPipeline.Run";

        public string OperationName => Operation;
    }

    private sealed class OtherHandler : IPipelineHandler<OtherContext>
    {
        public Task HandleAsync(OtherContext context, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    // Records the name of every activity that stops on one source, whoever started it.
    private sealed class SourceRecorder : IDisposable
    {
        private readonly ConcurrentQueue<string> _operationNames = new();
        private readonly ActivityListener _listener;

        public SourceRecorder(string sourceName)
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == sourceName,
                Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStopped = activity => _operationNames.Enqueue(activity.OperationName),
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public IReadOnlyList<string> OperationNames => [.. _operationNames];

        public void Dispose()
        {
            _listener.Dispose();
        }
    }

    // Its Commands logger reports every level disabled, and counts how often it
    // is asked and how often it is written to anyway.
    private sealed class DisabledLevelsLoggerProvider : ILoggerProvider
    {
        public int Checks { get; private set; }

        public int Writes { get; private set; }

        public ILogger CreateLogger(string categoryName)
        {
            return categoryName == CommandTelemetry.Name ? new CountingLogger(this) : NullLogger.Instance;
        }

        public void Dispose()
        {
            // The provider holds nothing to release.
        }

        private sealed class CountingLogger(DisabledLevelsLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                provider.Checks++;
                return false;
            }

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                provider.Writes++;
            }
        }
    }
}
