using ArchPillar.Extensions.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Testing;

public class ServiceProviderDispatchExtensionsTests
{
    [Fact]
    public async Task DispatchAsync_UsesAFreshScopePerDispatchAsync()
    {
        var log = new MarkerLog();
        using IHost host = CommandTestHost.Create(services =>
        {
            services.AddSingleton(log);
            services.AddScoped<ScopeMarker>();
            services.AddCommandHandler<Mark, MarkHandler>();
        });

        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Mark()));
        await host.Services.DispatchAsync(dispatcher => dispatcher.SendAsync(new Mark()));

        Assert.Equal(2, log.Markers.Count);
        Assert.NotSame(log.Markers[0], log.Markers[1]);
    }

    private sealed record Mark : ICommand;

    private sealed class ScopeMarker;

    private sealed class MarkerLog
    {
        public List<ScopeMarker> Markers { get; } = [];
    }

    private sealed class MarkHandler(ScopeMarker marker, MarkerLog log) : ICommandHandler<Mark>
    {
        public Task<OperationResult> HandleAsync(Mark command, CancellationToken cancellationToken)
        {
            log.Markers.Add(marker);
            return Task.FromResult(OperationResult.NoContent());
        }
    }
}
