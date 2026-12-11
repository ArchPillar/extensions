using System.Diagnostics;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class CommandActivityTests
{
    // Uniquely-named so other tests dispatching CancelOrder / CreateOrder /
    // AddItem in parallel don't add their activities to the listener buffer.
    private sealed record TelemetryProbe : ICommand;

    private sealed class TelemetryProbeHandler : CommandHandlerBase<TelemetryProbe>
    {
        public override Task ValidateAsync(TelemetryProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(TelemetryProbe command, CancellationToken cancellationToken)
            => NoContent();
    }

    [Fact]
    public async Task Dispatch_WithListener_StartsActivityForCommandAsync()
    {
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.DisplayName == "Commands.TelemetryProbe")
                {
                    stopped.Add(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using IHost host = BuildHost();
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        await dispatcher.SendAsync(new TelemetryProbe());

        Activity activity = Assert.Single(stopped);
        Assert.Equal("Commands.TelemetryProbe", activity.DisplayName);
        Assert.Contains(activity.TagObjects, t => t.Key == "command.type");
    }

    [Fact]
    public async Task Dispatch_NoListener_IsPassThroughAsync()
    {
        using IHost host = BuildHost();
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new TelemetryProbe());
        Assert.True(result.IsSuccess);
    }

    private sealed record FailingProbe : ICommand;

    private sealed class FailingProbeHandler : CommandHandlerBase<FailingProbe>
    {
        public override Task ValidateAsync(FailingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(FailingProbe command, CancellationToken cancellationToken)
            => Conflict("Probe is conflicted.");
    }

    [Fact]
    public async Task Dispatch_HandlerReturnsFailure_ActivityRecordsErrorStatusAsync()
    {
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.DisplayName == "Commands.FailingProbe")
                {
                    stopped.Add(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using IHost host = BuildFailingHost();
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        await dispatcher.SendAsync(new FailingProbe());

        Activity activity = Assert.Single(stopped);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Contains(activity.TagObjects, t => t.Key == "command.status" && (int)(t.Value ?? -1) == (int)OperationStatus.Conflict);
    }

    [Fact]
    public async Task Dispatch_HandlerThrowsOperationException_ActivityRecordsErrorStatusAsync()
    {
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.DisplayName == "Commands.ThrowingProbe")
                {
                    stopped.Add(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using IHost host = BuildThrowingHost();
        using IServiceScope scope = host.Services.CreateScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        await dispatcher.SendAsync(new ThrowingProbe());

        Activity activity = Assert.Single(stopped);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    private sealed record ThrowingProbe : ICommand;

    private sealed class ThrowingProbeHandler : CommandHandlerBase<ThrowingProbe>
    {
        public override Task ValidateAsync(ThrowingProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(ThrowingProbe command, CancellationToken cancellationToken)
            => throw OperationResult.NotFound("Probe missing.");
    }

    private static IHost BuildFailingHost()
    {
        return CommandsTestHost.Create(services => services.AddCommandHandler<FailingProbe, FailingProbeHandler>());
    }

    private static IHost BuildThrowingHost()
    {
        return CommandsTestHost.Create(services => services.AddCommandHandler<ThrowingProbe, ThrowingProbeHandler>());
    }

    private static IHost BuildHost()
    {
        return CommandsTestHost.Create(services => services.AddCommandHandler<TelemetryProbe, TelemetryProbeHandler>());
    }
}
