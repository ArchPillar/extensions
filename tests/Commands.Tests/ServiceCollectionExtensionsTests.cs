using System.Diagnostics;
using System.Diagnostics.Metrics;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Commands.Testing;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArchPillar.Extensions.Commands;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddCommands_RegistersDispatcher_AndPipeline()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>());

        using IServiceScope scope = host.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<ICommandDispatcher>());
        Assert.NotNull(scope.ServiceProvider.GetService<Pipeline<CommandContext>>());
    }

    [Fact]
    public async Task AddCommands_MiddlewareRegisteredBefore_HasItsExceptionTurnedIntoAResultAsync()
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddPipelineMiddleware<CommandContext, ThrowingMiddleware>();
        builder.Services.AddCommands();
        builder.Services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
        using IHost host = builder.Build();

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        ICommandDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        OperationResult result = await dispatcher.SendAsync(new CompositionProbe());

        Assert.Equal(OperationStatus.InternalServerError, result.Status);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public async Task AddCommands_MiddlewareRegisteredBefore_RunsInsideTheSpanAsync()
    {
        using var recorder = new CommandActivityRecorder();
        var log = new CompositionLog();
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton(log);
        builder.Services.AddPipelineMiddleware<CommandContext, SpanRecordingMiddleware>();
        builder.Services.AddCommands();
        builder.Services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
        using IHost host = builder.Build();

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().SendAsync(new CompositionProbe());

        Assert.Equal(["Commands.CompositionProbe"], log.Entries);
    }

    [Fact]
    public void AddCommands_CalledTwice_RegistersEverythingOnce()
    {
        IServiceCollection once = new ServiceCollection().AddCommands();
        IServiceCollection twice = new ServiceCollection().AddCommands().AddCommands();

        Assert.Equal(once.Select(descriptor => descriptor.ServiceType), twice.Select(descriptor => descriptor.ServiceType));
    }

    [Fact]
    public async Task AddCommands_CalledTwice_StartsOneSpanPerDispatchAsync()
    {
        using var recorder = new CommandActivityRecorder();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommands();
            services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new CompositionProbe()));

        Assert.Single(recorder.For<CompositionProbe>());
    }

    [Fact]
    public async Task AddCommands_ScopedUserMiddleware_ResolvesFromTheDispatchScopeAsync()
    {
        var log = new CompositionLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddScoped<ScopeMarker>();
            services.AddPipelineMiddleware<CommandContext, ScopeRecordingMiddleware>();
            services.AddCommandHandler<CompositionProbe, ScopeRecordingHandler>();
        });

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().SendAsync(new CompositionProbe());

        Assert.Equal(2, log.Markers.Count);
        Assert.Same(scope.ServiceProvider.GetRequiredService<ScopeMarker>(), log.Markers[0]);
        Assert.Same(log.Markers[0], log.Markers[1]);
    }

    // Without the Development environment, so ValidateOnBuild does not reject a
    // broken dependency before ValidateCommandRegistrations gets to report it.
    private static IHost BuildUnvalidatedHost(Action<IServiceCollection> configure)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddCommands();
        configure(builder.Services);
        return builder.Build();
    }

    private sealed record CompositionProbe : ICommand;

    private sealed class CompositionProbeHandler : CommandHandlerBase<CompositionProbe>
    {
        public override Task ValidateAsync(CompositionProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CompositionProbe command, CancellationToken cancellationToken)
            => NoContent();
    }

    private sealed class ScopeRecordingHandler(ScopeMarker marker, CompositionLog log) : CommandHandlerBase<CompositionProbe>
    {
        public override Task ValidateAsync(CompositionProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CompositionProbe command, CancellationToken cancellationToken)
        {
            log.Markers.Add(marker);
            return NoContent();
        }
    }

    private sealed class ThrowingMiddleware : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Middleware failed.");
    }

    private sealed class SpanRecordingMiddleware(CompositionLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.Entries.Add(Activity.Current?.OperationName ?? "(no span)");
            return next(context, cancellationToken);
        }
    }

    private sealed class ScopeRecordingMiddleware(ScopeMarker marker, CompositionLog log) : IPipelineMiddleware<CommandContext>
    {
        public Task InvokeAsync(CommandContext context, PipelineDelegate<CommandContext> next, CancellationToken cancellationToken = default)
        {
            log.Markers.Add(marker);
            return next(context, cancellationToken);
        }
    }

    private sealed class ScopeMarker;

    private sealed class CompositionLog
    {
        public List<string> Entries { get; } = [];

        public List<ScopeMarker> Markers { get; } = [];
    }

    [Fact]
    public void ValidateCommandRegistrations_NoHandlers_Passes()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        // No handlers — nothing to validate, but the call should succeed.
        host.Services.ValidateCommandRegistrations();
    }

    [Fact]
    public void AddCommands_WithoutLogging_FailsToBuildNamingTheLoggerFactory()
    {
        var services = new ServiceCollection();
        services.AddMetrics();
        services.AddCommands();

        AggregateException exception = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }));

        Assert.Contains(nameof(ILoggerFactory), exception.Message);
    }

    [Fact]
    public void AddCommands_WithoutMetrics_FailsToBuildNamingTheMeterFactory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCommands();

        AggregateException exception = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }));

        Assert.Contains(nameof(IMeterFactory), exception.Message);
    }

    [Fact]
    public void ValidateCommandRegistrations_BatchHandlerWithoutCommandHandler_Throws()
    {
        using IHost host = CommandTestHost.Create(services => services.AddBatchCommandHandler<CompositionProbe, CompositionProbeBatchHandler>());

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => host.Services.ValidateCommandRegistrations());

        Assert.Contains(typeof(CompositionProbe).FullName!, exception.Message);
        Assert.Contains("ICommandHandler<CompositionProbe>", exception.Message);
    }

    [Fact]
    public void ValidateCommandRegistrations_BatchHandlerWithBrokenDependency_Throws()
    {
        using IHost host = BuildUnvalidatedHost(services =>
        {
            services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
            services.AddBatchCommandHandler<CompositionProbe, BrokenBatchHandler>();
        });

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => host.Services.ValidateCommandRegistrations());

        Assert.Contains(typeof(CompositionProbe).FullName!, exception.Message);
        Assert.Contains(nameof(MissingDependency), exception.InnerException?.Message);
    }

    [Fact]
    public void ValidateCommandRegistrations_HandlerWithBrokenDependency_Throws()
    {
        using IHost host = BuildUnvalidatedHost(services => services.AddCommandHandler<CompositionProbe, BrokenHandler>());

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => host.Services.ValidateCommandRegistrations());

        Assert.Contains(typeof(CompositionProbe).FullName!, exception.Message);
        Assert.Contains(nameof(MissingDependency), exception.InnerException?.Message);
    }

    [Fact]
    public void ValidateCommandRegistrations_AllResolvable_ReturnsTheProvider()
    {
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
            services.AddBatchCommandHandler<CompositionProbe, CompositionProbeBatchHandler>();
        });

        Assert.Same(host.Services, host.Services.ValidateCommandRegistrations());
    }

    [Fact]
    public void AddCommandHandler_CommandIsAlsoAnotherCommand_Throws()
    {
        var services = new ServiceCollection();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => services.AddCommandHandler<TwoFaced, Guid, TwoFacedHandler>());

        Assert.Contains(typeof(TwoFaced).FullName!, exception.Message);
        Assert.Contains("ICommand and ICommand<Guid>", exception.Message);
    }

    [Fact]
    public void AddCommandHandler_NoResultRegistrationOfACommandThatIsAlsoAnother_Throws()
    {
        var services = new ServiceCollection();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => services.AddCommandHandler<TwoFaced, TwoFacedNoResultHandler>());

        Assert.Contains("ICommand and ICommand<Guid>", exception.Message);
    }

    [Fact]
    public void AddCommandHandler_CommandWithTwoResultTypes_Throws()
    {
        var services = new ServiceCollection();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => services.AddCommandHandler<TwoResults, int, TwoResultsHandler>());

        Assert.Contains("ICommand<Int32> and ICommand<String>", exception.Message);
    }

    private sealed record TwoFaced : ICommand, ICommand<Guid>;

    private sealed class TwoFacedHandler : ICommandHandler<TwoFaced, Guid>
    {
        public Task<OperationResult<Guid>> HandleAsync(TwoFaced command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Ok(Guid.NewGuid()));
    }

    private sealed class TwoFacedNoResultHandler : ICommandHandler<TwoFaced>
    {
        public Task<OperationResult> HandleAsync(TwoFaced command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed record TwoResults : ICommand<int>, ICommand<string>;

    private sealed class TwoResultsHandler : ICommandHandler<TwoResults, int>
    {
        public Task<OperationResult<int>> HandleAsync(TwoResults command, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.Ok(1));
    }

    private sealed class MissingDependency;

    private sealed class BrokenHandler(MissingDependency dependency) : CommandHandlerBase<CompositionProbe>
    {
        public MissingDependency Dependency { get; } = dependency;

        public override Task ValidateAsync(CompositionProbe command, IValidationContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override Task<OperationResult> HandleAsync(CompositionProbe command, CancellationToken cancellationToken)
            => NoContent();
    }

    private sealed class CompositionProbeBatchHandler : IBatchCommandHandler<CompositionProbe>
    {
        public Task<OperationResult> HandleBatchAsync(IReadOnlyList<CompositionProbe> commands, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    private sealed class BrokenBatchHandler(MissingDependency dependency) : IBatchCommandHandler<CompositionProbe>
    {
        public MissingDependency Dependency { get; } = dependency;

        public Task<OperationResult> HandleBatchAsync(IReadOnlyList<CompositionProbe> commands, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult.NoContent());
    }

    [Fact]
    public void Registry_TryGet_FindsOnlyRegisteredCommands()
    {
        using IHost host = CommandTestHost.Create(services => services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>());

        CommandRegistry registry = host.Services.GetRequiredService<CommandRegistry>();

        Assert.True(registry.TryGet(typeof(CancelOrder), out CommandRegistration? registration));
        Assert.Equal(typeof(CancelOrder), registration.CommandType);

        Assert.False(registry.TryGet(typeof(CreateOrder), out _));
    }
}
