using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Principal;

public class PrincipalServiceProviderExtensionsTests
{
    private static readonly ServiceProviderOptions _validating = new() { ValidateScopes = true, ValidateOnBuild = true };

    [Fact]
    public void EstablishPrincipal_Principal_IsWhatTheScopeReads()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        ClaimsPrincipal alice = TestPrincipals.Authenticated("alice");

        scope.ServiceProvider.EstablishPrincipal(alice);

        Assert.Same(alice, scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Principal);
    }

    [Fact]
    public void Principal_NotEstablished_ThrowsNamingTheFix()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        ICurrentPrincipal currentPrincipal = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => currentPrincipal.Principal);

        Assert.Contains("UseCurrentPrincipal()", exception.Message, StringComparison.Ordinal);
        Assert.Contains("EstablishPrincipal", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EstablishPrincipal_InOneScope_IsNotSeenByAnother()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope established = provider.CreateScope();
        using IServiceScope other = provider.CreateScope();

        established.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("alice"));

        ICurrentPrincipal otherPrincipal = other.ServiceProvider.GetRequiredService<ICurrentPrincipal>();
        Assert.Throws<InvalidOperationException>(() => otherPrincipal.Principal);
    }

    [Fact]
    public void EstablishPrincipal_Twice_Throws()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        scope.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("alice"));

        Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("bob")));
    }

    [Fact]
    public void EstablishPrincipal_RootProviderWithScopeValidation_Throws()
    {
        // The library has no root guard of its own; it relies on the container's scope validation.
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);

        Assert.Throws<InvalidOperationException>(() => provider.EstablishPrincipal(TestPrincipals.Authenticated("alice")));
    }

    [Fact]
    public void EstablishPrincipal_WithoutAddCurrentPrincipal_ThrowsNamingTheFix()
    {
        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("alice")));

        Assert.Contains("AddCurrentPrincipal()", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EstablishPrincipal_NullPrincipal_Throws()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();

        Assert.Throws<ArgumentNullException>(() => scope.ServiceProvider.EstablishPrincipal(null!));
    }

    [Fact]
    public void EstablishPrincipal_AfterScopeDisposed_ThrowsObjectDisposed()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        IServiceScope scope = provider.CreateScope();
        IServiceProvider scopedServices = scope.ServiceProvider;

        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => scopedServices.EstablishPrincipal(TestPrincipals.Authenticated("alice")));
    }

    [Fact]
    public void Principal_AfterScopeDisposed_ThrowsObjectDisposed()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        IServiceScope scope = provider.CreateScope();
        scope.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("alice"));
        ICurrentPrincipal captured = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();

        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => captured.Principal);
    }
}
