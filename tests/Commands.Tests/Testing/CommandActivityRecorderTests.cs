using System.Diagnostics;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Testing;

public class CommandActivityRecorderTests
{
    [Fact]
    public async Task For_RecordsOnlyTheRequestedCommandTypeAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<Alpha, AlphaHandler>();
            services.AddCommandHandler<Beta, BetaHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Alpha()));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Beta()));

        Activity activity = Assert.Single(recorder.For<Alpha>());
        Assert.Equal(typeof(Alpha).FullName, activity.GetTagItem(CommandActivitySource.CommandTypeTag));
    }

    [Fact]
    public async Task For_IgnoresASameNamedCommandOfAnotherClassAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<First.Probe, First.ProbeHandler>();
            services.AddCommandHandler<Second.Probe, Second.ProbeHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new First.Probe()));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Second.Probe()));

        Assert.Single(recorder.For<First.Probe>());
    }

    [Fact]
    public async Task Dispose_StopsRecordingAsync()
    {
        var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<Alpha, AlphaHandler>());

        recorder.Dispose();
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Alpha()));

        Assert.Empty(recorder.For<Alpha>());
    }

    private sealed record Alpha : ICommand;

    private sealed class AlphaHandler : ICommandHandler<Alpha>
    {
        public Task<OperationResult> HandleAsync(Alpha command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed record Beta : ICommand;

    private sealed class BetaHandler : ICommandHandler<Beta>
    {
        public Task<OperationResult> HandleAsync(Beta command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    // Two commands with the same simple name, so the same activity display name.
    private static class First
    {
        public sealed record Probe : ICommand;

        public sealed class ProbeHandler : ICommandHandler<Probe>
        {
            public Task<OperationResult> HandleAsync(Probe command, CancellationToken cancellationToken)
                => Task.FromResult(OperationResult.NoContent());
        }
    }

    private static class Second
    {
        public sealed record Probe : ICommand;

        public sealed class ProbeHandler : ICommandHandler<Probe>
        {
            public Task<OperationResult> HandleAsync(Probe command, CancellationToken cancellationToken)
                => Task.FromResult(OperationResult.NoContent());
        }
    }
}
