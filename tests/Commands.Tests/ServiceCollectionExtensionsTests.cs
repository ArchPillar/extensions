using ArchPillar.Extensions.Commands.Internal;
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
    public void AddCommands_CalledTwice_DoesNotDoubleRegisterMiddlewares()
    {
        using IHost host = CommandsTestHost.Create(services =>
        {
            services.AddCommands();
            services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>();
        });

        using IServiceScope scope = host.Services.CreateScope();
        IEnumerable<IPipelineMiddleware<CommandContext>> middlewares =
            scope.ServiceProvider.GetServices<IPipelineMiddleware<CommandContext>>();

        // Built-ins: ActivityMiddleware + ExceptionMiddleware. Validation runs
        // inside the router, not as a middleware, so it doesn't appear here.
        Assert.Equal(2, middlewares.Count());
    }

    [Fact]
    public void ValidateCommandRegistrations_NoHandlers_Passes()
    {
        using IHost host = CommandsTestHost.Create(_ => { });

        // No handlers — nothing to validate, but the call should succeed.
        host.Services.ValidateCommandRegistrations();
    }

    [Fact]
    public void Registry_LookupResolvesLazily()
    {
        using IHost host = CommandsTestHost.Create(services => services.AddCommandHandler<CancelOrder, TestCancelOrderHandler>());

        CommandInvokerRegistry registry = host.Services.GetRequiredService<CommandInvokerRegistry>();

        Assert.True(registry.TryGet(typeof(CancelOrder), out CommandInvokerDescriptor d));
        Assert.Equal(typeof(CancelOrder), d.CommandType);

        Assert.False(registry.TryGet(typeof(CreateOrder), out _));
    }
}
