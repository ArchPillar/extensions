using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Testing;

public class CommandTestHostTests
{
    [Fact]
    public void Create_RegistersTheDispatcher()
    {
        using IHost host = CommandTestHost.Create(_ => { });

        using IServiceScope scope = host.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<ICommandDispatcher>());
    }

    [Fact]
    public void Create_SingletonCapturingAScopedService_FailsAtBuild()
    {
        Assert.Throws<AggregateException>(() => CommandTestHost.Create(services =>
        {
            services.AddScoped<ScopedDependency>();
            services.AddSingleton<SingletonConsumer>();
        }));
    }

    private sealed class ScopedDependency;

    private sealed class SingletonConsumer(ScopedDependency dependency)
    {
        public ScopedDependency Dependency { get; } = dependency;
    }
}
