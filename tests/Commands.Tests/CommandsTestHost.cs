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
}
