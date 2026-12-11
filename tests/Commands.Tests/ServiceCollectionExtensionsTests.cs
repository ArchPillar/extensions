using System.Diagnostics;
using ArchPillar.Extensions.Commands.Internal;
using ArchPillar.Extensions.Commands.Validation;
using ArchPillar.Extensions.Operations;
using ArchPillar.Extensions.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddCommands_RegistersDispatcher_AndPipeline()
    {
        using IHost host = CommandsTestHost.Create(services => services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>());

        using IServiceScope scope = host.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<ICommandDispatcher>());
        Assert.NotNull(scope.ServiceProvider.GetService<Pipeline<CommandContext>>());
    }

    [Fact]
    public async Task AddCommands_MiddlewareRegisteredBefore_RunsInsideTheExceptionMiddlewareAsync()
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
        using ActivityListener listener = ListenToCommands(_ => { });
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
    public async Task AddCommands_CalledTwice_StartsOneSpanPerDispatchAsync()
    {
        var spans = 0;
        using ActivityListener listener = ListenToCommands(activity =>
        {
            if (activity.DisplayName == "Commands.CompositionProbe")
            {
                Interlocked.Increment(ref spans);
            }
        });
        using IHost host = CommandsTestHost.Create(services =>
        {
            services.AddCommands();
            services.AddCommandHandler<CompositionProbe, CompositionProbeHandler>();
        });

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().SendAsync(new CompositionProbe());

        Assert.Equal(1, spans);
    }

    [Fact]
    public async Task AddCommands_ScopedUserMiddleware_ResolvesFromTheDispatchScopeAsync()
    {
        var log = new CompositionLog();
        using IHost host = CommandsTestHost.Create(services =>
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

    private static ActivityListener ListenToCommands(Action<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CommandActivitySource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = stopped,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    // Uniquely named so spans from other test classes never match.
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
        using IHost host = CommandsTestHost.Create(_ => { });

        // No handlers — nothing to validate, but the call should succeed.
        host.Services.ValidateCommandRegistrations();
    }

    [Fact]
    public void Registry_TryGet_FindsOnlyRegisteredCommands()
    {
        using IHost host = CommandsTestHost.Create(services => services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>());

        CommandRegistry registry = host.Services.GetRequiredService<CommandRegistry>();

        Assert.True(registry.TryGet(typeof(CancelOrder), out CommandRegistration? registration));
        Assert.Equal(typeof(CancelOrder), registration.CommandType);

        Assert.False(registry.TryGet(typeof(CreateOrder), out _));
    }
}
