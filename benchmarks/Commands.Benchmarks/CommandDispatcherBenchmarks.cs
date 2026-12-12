using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Benchmarks;

// One dispatch through the default pipeline, against calling the handler
// directly. The yielding handler completes asynchronously, as a handler that
// awaits I/O does, so every async layer's state machine shows up.
[MemoryDiagnoser]
public class CommandDispatcherBenchmarks
{
    private readonly NoopValueHandler _handler = new();
    private ServiceProvider _provider = null!;
    private IServiceScope _scope = null!;
    private ICommandDispatcher _dispatcher = null!;

    [GlobalSetup]
    public void Setup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddCommands();
        services.AddCommandHandler<NoopCommand, NoopHandler>();
        services.AddCommandHandler<NoopValueCommand, int, NoopValueHandler>();
        services.AddCommandHandler<YieldingValueCommand, int, YieldingValueHandler>();
        services.AddCommandHandler<InvalidValueCommand, int, InvalidValueHandler>();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _dispatcher = _scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _scope.Dispose();
        _provider.Dispose();
    }

    [Benchmark(Baseline = true)]
    public Task<OperationResult<int>> Handler_DirectCallAsync()
        => _handler.HandleAsync(new NoopValueCommand(), CancellationToken.None);

    [Benchmark]
    public Task<OperationResult> SendAsync_NoResultAsync()
        => _dispatcher.SendAsync(new NoopCommand());

    [Benchmark]
    public Task<OperationResult<int>> SendAsync_ResultBearingAsync()
        => _dispatcher.SendAsync(new NoopValueCommand());

    [Benchmark]
    public Task<OperationResult> SendAsync_ResultBearingAsDispatchableAsync()
    {
        IDispatchable command = new NoopValueCommand();
        return _dispatcher.SendAsync(command);
    }

    [Benchmark]
    public Task<OperationResult<int>> SendAsync_YieldingHandlerAsync()
        => _dispatcher.SendAsync(new YieldingValueCommand());

    [Benchmark]
    public Task<OperationResult<int>> SendAsync_ValidationFailureAsync()
        => _dispatcher.SendAsync(new InvalidValueCommand());

    [Benchmark]
    public Task<OperationResult> ValidateAsync_ResultBearingAsync()
        => _dispatcher.ValidateAsync(new NoopValueCommand());

    public sealed record NoopCommand : ICommand;

    public sealed record NoopValueCommand : ICommand<int>;

    public sealed record YieldingValueCommand : ICommand<int>;

    public sealed record InvalidValueCommand : ICommand<int>;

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

    public sealed class YieldingValueHandler : ICommandHandler<YieldingValueCommand, int>
    {
        public async Task<OperationResult<int>> HandleAsync(YieldingValueCommand command, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return OperationResult.Ok(42);
        }
    }

    public sealed class InvalidValueHandler : ICommandHandler<InvalidValueCommand, int>
    {
        private static readonly OperationError _required = new("required", "Name is required.", OperationStatus.BadRequest);

        public Task ValidateAsync(InvalidValueCommand command, IValidationContext context, CancellationToken cancellationToken)
        {
            context.AddError("Name", _required);
            return Task.CompletedTask;
        }

        public Task<OperationResult<int>> HandleAsync(InvalidValueCommand command, CancellationToken cancellationToken)
            => OperationResult.Ok(42);
    }
}
