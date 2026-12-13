using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Internal;

public class CommandInstrumentationTests
{
    [Fact]
    public async Task Dispose_WithTheHost_DisposesTheActivitySourceAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using (IHost host = CommandTestHost.Create(services => services.AddCommandHandler<InstrumentationProbe, InstrumentationProbeHandler>()))
        {
            await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new InstrumentationProbe()));
        }

        // The recorder still listens, so a source that kept its listeners was
        // not disposed.
        ActivitySource source = Assert.Single(recorder.For<InstrumentationProbe>()).Source;
        Assert.False(source.HasListeners());
    }

    [Fact]
    public async Task RecordEnded_TwoHosts_MeasuresOnlyOnTheDispatchingHostsMeterAsync()
    {
        using IHost dispatching = CommandTestHost.Create(services => services.AddCommandHandler<InstrumentationProbe, InstrumentationProbeHandler>());
        using IHost idle = CommandTestHost.Create(services => services.AddCommandHandler<InstrumentationProbe, InstrumentationProbeHandler>());
        using MetricCollector<double> dispatchingCollector = DurationCollector(dispatching);
        using MetricCollector<double> idleCollector = DurationCollector(idle);

        // The idle host's histogram exists too, so its empty collector shows the
        // hosts are kept apart rather than that it has no histogram.
        _ = idle.Services.GetRequiredService<CommandInstrumentation>();
        await dispatching.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new InstrumentationProbe()));

        Assert.Single(dispatchingCollector.GetMeasurementSnapshot());
        Assert.Empty(idleCollector.GetMeasurementSnapshot());
    }

    private static MetricCollector<double> DurationCollector(IHost host)
        => new(host.Services.GetRequiredService<IMeterFactory>(), CommandTelemetry.Name, CommandTelemetry.DispatchDuration);

    private sealed record InstrumentationProbe : ICommand;

    private sealed class InstrumentationProbeHandler : CommandHandlerBase<InstrumentationProbe>
    {
        public override Task ValidateAsync(InstrumentationProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(InstrumentationProbe command, CancellationToken cancellationToken)
            => NoContent();
    }
}
