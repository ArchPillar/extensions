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
    public void EstablishPrincipal_RootProvider_Throws()
    {
        // Scope validation is off, so this exercises the library's own guard rather than the container's.
        using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => provider.EstablishPrincipal(TestPrincipals.Authenticated("alice")));

        Assert.Contains("root", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EstablishPrincipalAsync_RootProvider_ThrowsAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider();
        var serialized = await new JsonPrincipalSerializer().SerializeAsync(TestPrincipals.Authenticated("alice"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.EstablishPrincipalAsync(serialized).AsTask());
    }

    [Fact]
    public async Task EstablishPrincipal_AsyncScopeWithoutScopeValidation_IsNotMistakenForTheRootAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        ClaimsPrincipal alice = TestPrincipals.Authenticated("alice");

        scope.ServiceProvider.EstablishPrincipal(alice);

        Assert.Same(alice, scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Principal);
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
    public async Task EstablishPrincipalAsync_NullString_ThrowsAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<ArgumentNullException>(() => scope.ServiceProvider.EstablishPrincipalAsync(null!).AsTask());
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

    [Fact]
    public async Task EstablishPrincipalAsync_SerializedPrincipal_IsEstablishedAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        var serialized = await new JsonPrincipalSerializer().SerializeAsync(TestPrincipals.Authenticated("alice", "admin"));

        await scope.ServiceProvider.EstablishPrincipalAsync(serialized);

        ClaimsPrincipal principal = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Principal;
        Assert.Equal("alice", principal.Identity?.Name);
        Assert.True(principal.IsInRole("admin"));
    }

    [Fact]
    public async Task EstablishPrincipalAsync_AlreadyEstablished_ThrowsBeforeDeserializingAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        scope.ServiceProvider.EstablishPrincipal(TestPrincipals.Authenticated("alice"));

        // Not a valid serialized principal: an InvalidOperationException proves the scope was checked first.
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.EstablishPrincipalAsync("not json").AsTask());
    }

    [Fact]
    public async Task EstablishPrincipalAsync_InvalidInput_LeavesTheScopeUnestablishedAsync()
    {
        await using ServiceProvider provider = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<FormatException>(() => scope.ServiceProvider.EstablishPrincipalAsync("not json").AsTask());

        ICurrentPrincipal currentPrincipal = scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>();
        Assert.Throws<InvalidOperationException>(() => currentPrincipal.Principal);
    }

    [Fact]
    public async Task EstablishPrincipalAsync_CancellationToken_IsPassedToTheSerializerAsync()
    {
        await using ServiceProvider provider = new ServiceCollection()
            .AddCurrentPrincipal<RecordingPrincipalSerializer>()
            .BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        using var cancellation = new CancellationTokenSource();

        await scope.ServiceProvider.EstablishPrincipalAsync("recorded", cancellation.Token);

        var serializer = (RecordingPrincipalSerializer)scope.ServiceProvider.GetRequiredService<IPrincipalSerializer>();
        Assert.Equal(cancellation.Token, serializer.LastToken);
    }

    [Fact]
    public async Task EstablishPrincipalAsync_ScopedSerializer_IsResolvedFromTheScopeAsync()
    {
        var services = new ServiceCollection();
        services.AddScoped<UserDirectory>();
        services.AddCurrentPrincipal<DirectoryPrincipalSerializer>();
        await using ServiceProvider provider = services.BuildServiceProvider(_validating);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.EstablishPrincipalAsync("42");

        Assert.Equal("alice", scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Principal.Identity?.Name);
    }
}
