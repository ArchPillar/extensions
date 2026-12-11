using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArchPillar.Extensions.Commands.Testing;

/// <summary>
/// Builds a real <see cref="IHost"/> for command tests, the way an application
/// does: <see cref="ServiceCollectionExtensions.AddCommands"/>, then your
/// registrations, with the scope validation the Development environment turns
/// on.
/// </summary>
public static class CommandTestHost
{
    /// <summary>
    /// Creates a host with the command dispatcher and your registrations.
    /// </summary>
    /// <param name="configure">Registers your handlers, middlewares and their dependencies.</param>
    /// <returns>The built host. Dispose it at the end of the test.</returns>
    /// <exception cref="AggregateException">
    /// Thrown when a registered service cannot be constructed, or a singleton
    /// captures a scoped service.
    /// </exception>
    public static IHost Create(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Development,
        });

        builder.Services.AddCommands();
        configure(builder.Services);
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        }));

        return builder.Build();
    }
}
