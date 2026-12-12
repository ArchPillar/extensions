using System.Diagnostics;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandActivityTests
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
    public async Task Dispatch_NoListener_IsPassThroughAsync()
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
}
