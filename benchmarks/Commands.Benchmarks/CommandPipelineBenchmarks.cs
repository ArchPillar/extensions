using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Benchmarks;

// What a production pipeline adds to a dispatch: wrapping middlewares of your
// own (a transaction, logging), a telemetry listener recording every span, and
// a metrics listener collecting every dispatch duration.
[MemoryDiagnoser]
public class CommandPipelineBenchmarks
{
    private ServiceProvider _provider = null!;
    private IServiceScope _scope = null!;
    private ICommandDispatcher _dispatcher = null!;
    private ActivityListener? _listener;
    private MeterListener? _meterListener;

    [Params(0, 3)]
    public int Middlewares { get; set; }

    [Params(false, true)]
    public bool Listening { get; set; }

    [Params(false, true)]
    public bool Measuring { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddCommands();
        services.AddCommandHandler<NoopValueCommand, int, NoopValueHandler>();
        for (var i = 0; i < Middlewares; i++)
        {
            services.AddSingleton<IPipelineMiddleware<CommandContext>>(new WrappingMiddleware());
        }

        if (Listening)
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = static source => source.Name == CommandTelemetry.Name,
                Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            };
            ActivitySource.AddActivityListener(_listener);
        }

        if (Measuring)
        {
            _meterListener = new MeterListener
            {
                InstrumentPublished = static (instrument, listener) =>
                {
                    if (instrument.Meter.Name == CommandTelemetry.Name)
                    {
                        listener.EnableMeasurementEvents(instrument);
                    }
                },
            };
            _meterListener.SetMeasurementEventCallback<double>(static (_, _, _, _) => { });
            _meterListener.Start();
        }

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _dispatcher = _scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _listener?.Dispose();
        _meterListener?.Dispose();
        _scope.Dispose();
        _provider.Dispose();
    }

    [Benchmark]
    public Task<OperationResult<int>> SendAsync_ResultBearingAsync()
        => _dispatcher.SendAsync(new NoopValueCommand());

    public sealed record NoopValueCommand : ICommand<int>;

    public sealed class NoopValueHandler : ICommandHandler<NoopValueCommand, int>
    {
        public Task<OperationResult<int>> HandleAsync(NoopValueCommand command, CancellationToken cancellationToken)
            => OperationResult.Ok(42);
    }

    public sealed class WrappingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public async Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            await next(context, cancellationToken);
        }
    }
}
