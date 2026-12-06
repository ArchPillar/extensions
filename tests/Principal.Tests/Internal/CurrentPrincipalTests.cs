using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Principal.Internal;

public class CurrentPrincipalTests
{
    private static readonly ServiceProviderOptions _validating = new() { ValidateScopes = true, ValidateOnBuild = true };

    [Fact]
    public void Establish_Principal_IsWhatTheScopeReads()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        ClaimsPrincipal alice = TestPrincipals.Authenticated("alice");

        scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(alice);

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
        Assert.Contains("Establish", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Establish_InOneScope_IsNotSeenByAnother()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope established = provider.CreateScope();
        using IServiceScope other = provider.CreateScope();

        established.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(TestPrincipals.Authenticated("alice"));

        ICurrentPrincipal otherPrincipal = other.ServiceProvider.GetRequiredService<ICurrentPrincipal>();
        Assert.Throws<InvalidOperationException>(() => otherPrincipal.Principal);
    }

    [Fact]
    public void Establish_Twice_ThrowsSayingToStartANewScope()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        ICurrentPrincipal currentPrincipal = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();
        currentPrincipal.Establish(TestPrincipals.Authenticated("alice"));

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => currentPrincipal.Establish(TestPrincipals.Authenticated("bob")));

        Assert.Contains("new scope", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_FromRootProviderWithScopeValidation_Throws()
    {
        // The library has no root guard of its own; it relies on the container's scope validation.
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ICurrentPrincipal>());
    }

    [Fact]
    public void Establish_NullPrincipal_Throws()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        using IServiceScope scope = provider.CreateScope();
        ICurrentPrincipal currentPrincipal = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();

        Assert.Throws<ArgumentNullException>(() => currentPrincipal.Establish(null!));
    }

    [Fact]
    public void Establish_AfterScopeDisposed_ThrowsObjectDisposed()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        IServiceScope scope = provider.CreateScope();
        ICurrentPrincipal captured = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();

        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => captured.Establish(TestPrincipals.Authenticated("alice")));
    }

    [Fact]
    public void Principal_AfterScopeDisposed_ThrowsObjectDisposed()
    {
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        IServiceScope scope = provider.CreateScope();
        ICurrentPrincipal captured = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();
        captured.Establish(TestPrincipals.Authenticated("alice"));

        scope.Dispose();

        Assert.Throws<ObjectDisposedException>(() => captured.Principal);
    }
}
