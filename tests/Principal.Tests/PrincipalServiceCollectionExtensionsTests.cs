using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Principal;

public class PrincipalServiceCollectionExtensionsTests
{
    private static readonly ServiceProviderOptions _validating = new() { ValidateScopes = true, ValidateOnBuild = true };

    [Fact]
    public void AddCurrentPrincipal_CurrentPrincipal_IsScoped()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();

        ICurrentPrincipal firstRead = first.ServiceProvider.GetRequiredService<ICurrentPrincipal>();

        Assert.Same(firstRead, first.ServiceProvider.GetRequiredService<ICurrentPrincipal>());
        Assert.NotSame(firstRead, second.ServiceProvider.GetRequiredService<ICurrentPrincipal>());
    }

    [Fact]
    public void AddCurrentPrincipal_Serializer_IsJson()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();

        Assert.IsType<JsonPrincipalSerializer>(scope.ServiceProvider.GetRequiredService<IPrincipalSerializer>());
    }

    [Fact]
    public void AddCurrentPrincipalOfT_AfterAddCurrentPrincipal_ReplacesSerializer()
    {
        var services = new ServiceCollection();
        services.AddScoped<UserDirectory>();
        services.AddCurrentPrincipal();
        services.AddCurrentPrincipal<DirectoryPrincipalSerializer>();

        ServiceDescriptor serializer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPrincipalSerializer));
        Assert.Equal(typeof(DirectoryPrincipalSerializer), serializer.ImplementationType);
    }

    [Fact]
    public void AddCurrentPrincipalOfT_BeforeAddCurrentPrincipal_KeepsSerializer()
    {
        var services = new ServiceCollection();
        services.AddScoped<UserDirectory>();
        services.AddCurrentPrincipal<DirectoryPrincipalSerializer>();
        services.AddCurrentPrincipal();

        ServiceDescriptor serializer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPrincipalSerializer));
        Assert.Equal(typeof(DirectoryPrincipalSerializer), serializer.ImplementationType);
    }

    [Fact]
    public void AddCurrentPrincipalOfT_Serializer_IsScoped()
    {
        var services = new ServiceCollection();
        services.AddCurrentPrincipal<DirectoryPrincipalSerializer>();

        ServiceDescriptor serializer = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPrincipalSerializer));
        Assert.Equal(ServiceLifetime.Scoped, serializer.Lifetime);
    }

    [Fact]
    public void AddCurrentPrincipal_CalledTwice_RegistersOnce()
    {
        var services = new ServiceCollection();
        services.AddCurrentPrincipal();
        services.AddCurrentPrincipal();

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ICurrentPrincipal));
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IPrincipalSerializer));
    }
}
