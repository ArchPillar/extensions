using System.Security.Claims;
using ArchPillar.Extensions.Principal;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder;

public class PrincipalApplicationBuilderExtensionsTests
{
    private static readonly ServiceProviderOptions _validating = new() { ValidateScopes = true, ValidateOnBuild = true };

    [Fact]
    public async Task UseCurrentPrincipal_Request_ReadsHttpContextUserAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ClaimsPrincipal alice = Authenticated("alice");
        ClaimsPrincipal? seen = null;
        var app = new ApplicationBuilder(services);
        app.UseCurrentPrincipal();
        app.Run(context =>
        {
            seen = context.RequestServices.GetRequiredService<ICurrentPrincipal>().Principal;
            return Task.CompletedTask;
        });

        await SendAsync(app, services, alice);

        Assert.Same(alice, seen);
    }

    [Fact]
    public async Task UseCurrentPrincipal_UserReplacedBeforeIt_StoresTheReplacementAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ClaimsPrincipal bob = Authenticated("bob");
        ClaimsPrincipal? seen = null;
        var app = new ApplicationBuilder(services);
        app.Use((context, next) =>
        {
            // What authorization does when an endpoint names its own authentication scheme.
            context.User = bob;
            return next(context);
        });
        app.UseCurrentPrincipal();
        app.Run(context =>
        {
            seen = context.RequestServices.GetRequiredService<ICurrentPrincipal>().Principal;
            return Task.CompletedTask;
        });

        await SendAsync(app, services, Authenticated("alice"));

        Assert.Same(bob, seen);
    }

    [Fact]
    public async Task UseCurrentPrincipal_UserReplacedAfterIt_KeepsTheStoredUserAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ClaimsPrincipal alice = Authenticated("alice");
        ClaimsPrincipal? seen = null;
        var app = new ApplicationBuilder(services);
        app.UseCurrentPrincipal();
        app.Use((context, next) =>
        {
            context.User = Authenticated("bob");
            return next(context);
        });
        app.Run(context =>
        {
            seen = context.RequestServices.GetRequiredService<ICurrentPrincipal>().Principal;
            return Task.CompletedTask;
        });

        await SendAsync(app, services, alice);

        Assert.Same(alice, seen);
    }

    [Fact]
    public async Task UseCurrentPrincipal_ReadAfterTheRequestEnded_ThrowsObjectDisposedAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ICurrentPrincipal? captured = null;
        var app = new ApplicationBuilder(services);
        app.UseCurrentPrincipal();
        app.Run(context =>
        {
            captured = context.RequestServices.GetRequiredService<ICurrentPrincipal>();
            return Task.CompletedTask;
        });

        await SendAsync(app, services, Authenticated("alice"));

        Assert.NotNull(captured);
        Assert.Throws<ObjectDisposedException>(() => captured.Principal);
    }

    [Fact]
    public async Task UseCurrentPrincipal_PipelineReExecuted_KeepsTheRequestPrincipalAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ClaimsPrincipal alice = Authenticated("alice");
        var seen = new List<ClaimsPrincipal>();
        var app = new ApplicationBuilder(services);
        app.Use(async (context, next) =>
        {
            // What UseExceptionHandler and UseStatusCodePagesWithReExecute do: run the rest
            // of the pipeline again with the same HttpContext and the same request scope.
            await next(context);
            await next(context);
        });
        app.UseCurrentPrincipal();
        app.Run(context =>
        {
            seen.Add(context.RequestServices.GetRequiredService<ICurrentPrincipal>().Principal);
            return Task.CompletedTask;
        });

        await SendAsync(app, services, alice);

        Assert.Equal([alice, alice], seen);
    }

    [Fact]
    public async Task UseCurrentPrincipal_CalledTwice_EstablishesOnceAsync()
    {
        await using ServiceProvider services = new ServiceCollection().AddCurrentPrincipal().BuildServiceProvider(_validating);
        ClaimsPrincipal alice = Authenticated("alice");
        ClaimsPrincipal? seen = null;
        var app = new ApplicationBuilder(services);
        app.UseCurrentPrincipal();
        app.UseCurrentPrincipal();
        app.Run(context =>
        {
            seen = context.RequestServices.GetRequiredService<ICurrentPrincipal>().Principal;
            return Task.CompletedTask;
        });

        await SendAsync(app, services, alice);

        Assert.Same(alice, seen);
    }

    [Fact]
    public void UseCurrentPrincipal_ContainerCannotReportRegistrations_DoesNotThrowAtStartup()
    {
        var app = new ApplicationBuilder(new EmptyServiceProvider());

        Assert.Same(app, app.UseCurrentPrincipal());
    }

    [Fact]
    public void UseCurrentPrincipal_WithoutAddCurrentPrincipal_ThrowsAtStartup()
    {
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider(_validating);
        var app = new ApplicationBuilder(services);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => app.UseCurrentPrincipal());

        Assert.Contains("AddCurrentPrincipal()", exception.Message, StringComparison.Ordinal);
    }

    private static async Task SendAsync(ApplicationBuilder app, ServiceProvider services, ClaimsPrincipal user)
    {
        RequestDelegate pipeline = app.Build();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user };

        await pipeline(context);
    }

    private static ClaimsPrincipal Authenticated(string name)
    {
        return new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "Test"));
    }
}
