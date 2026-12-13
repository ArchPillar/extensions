using ArchPillar.Extensions.Operations;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Benchmarks;

[MemoryDiagnoser]
public class BatchDispatcherBenchmarks
{
    private ServiceProvider _fanOutProvider = null!;
    private ServiceProvider _batchProvider = null!;
    private IServiceScope _fanOutScope = null!;
    private IServiceScope _batchScope = null!;
    private ICommandDispatcher _fanOutDispatcher = null!;
    private ICommandDispatcher _batchDispatcher = null!;
    private NoopCommand[] _commands = null!;
    private IDispatchable[] _dispatchables = null!;
    private NoopValueCommand[] _valueCommands = null!;

    [Params(1, 16, 256)]
    public int BatchSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var fanOut = new ServiceCollection();
        fanOut.AddLogging();
        fanOut.AddMetrics();
        fanOut.AddCommands();
        fanOut.AddCommandHandler<NoopCommand, NoopHandler>();
        fanOut.AddCommandHandler<NoopValueCommand, int, NoopValueHandler>();
        _fanOutProvider = fanOut.BuildServiceProvider();
        _fanOutScope = _fanOutProvider.CreateScope();
        _fanOutDispatcher = _fanOutScope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        var batch = new ServiceCollection();
        batch.AddLogging();
        batch.AddMetrics();
        batch.AddCommands();
        batch.AddCommandHandler<NoopCommand, NoopHandler>();
        batch.AddBatchCommandHandler<NoopCommand, NoopBatchHandler>();
        _batchProvider = batch.BuildServiceProvider();
        _batchScope = _batchProvider.CreateScope();
        _batchDispatcher = _batchScope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        _commands = new NoopCommand[BatchSize];
        for (var i = 0; i < BatchSize; i++)
        {
            _commands[i] = new NoopCommand();
        }

        _dispatchables = [.. _commands];
        _valueCommands = new NoopValueCommand[BatchSize];
        for (var i = 0; i < BatchSize; i++)
        {
            _valueCommands[i] = new NoopValueCommand();
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _fanOutScope.Dispose();
        _fanOutProvider.Dispose();
        _batchScope.Dispose();
        _batchProvider.Dispose();
    }

    [Benchmark(Baseline = true)]
    public Task<OperationResult> SendBatchAsync_FanOutAsync()
        => _fanOutDispatcher.SendBatchAsync(_commands);

    [Benchmark]
    public Task<OperationResult<IReadOnlyList<int>>> SendBatchAsync_ResultBearingFanOutAsync()
        => _fanOutDispatcher.SendBatchAsync<NoopValueCommand, int>(_valueCommands);

    [Benchmark]
    public Task<OperationResult> SendBatchAsync_BatchHandlerAsync()
        => _batchDispatcher.SendBatchAsync(_commands);

    [Benchmark]
    public Task<OperationResult> SendBatchAsync_BatchHandlerDispatchableListAsync()
        => _batchDispatcher.SendBatchAsync(_dispatchables);

    public sealed record NoopCommand : ICommand;

    public sealed record NoopValueCommand : ICommand<int>;

    public sealed class NoopHandler : ICommandHandler<NoopCommand>
    {
        public Task<OperationResult> HandleAsync(NoopCommand command, CancellationToken cancellationToken)
            => OperationResult.Ok();
    }

    public sealed class NoopValueHandler : ICommandHandler<NoopValueCommand, int>
    {
        public Task<OperationResult<int>> HandleAsync(NoopValueCommand command, CancellationToken cancellationToken)
            => OperationResult.Ok(42);
    }

    public sealed class NoopBatchHandler : IBatchCommandHandler<NoopCommand>
    {
        public Task<OperationResult> HandleBatchAsync(
            IReadOnlyList<NoopCommand> commands,
            CancellationToken cancellationToken)
        {
            for (var i = 0; i < commands.Count; i++)
            {
                ArgumentNullException.ThrowIfNull(commands[i]);
            }

            return OperationResult.Ok();
        }
    }
}
