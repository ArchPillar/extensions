using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands;

// Builds a real IHost the way an application does: AddCommands(), then the
// test's registrations, with the scope validation the Development environment
// turns on.
internal static class CommandsTestHost
{
    public static IHost Create(Action<IServiceCollection> configure, bool validateOnBuild = true)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Development,
        });

        builder.Services.AddCommands();
        configure(builder.Services);
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = validateOnBuild,
        }));

        return builder.Build();
    }

    // One dispatch in its own scope, the way a request or a message handler runs.
    public static async Task<TResult> DispatchAsync<TResult>(this IHost host, Func<ICommandDispatcher, Task<TResult>> send)
    {
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        return await send(scope.ServiceProvider.GetRequiredService<ICommandDispatcher>());
    }
}
