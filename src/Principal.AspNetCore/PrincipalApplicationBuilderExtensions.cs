using ArchPillar.Extensions.Principal;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// <see cref="IApplicationBuilder"/> extensions that establish each request's
/// <see cref="ICurrentPrincipal"/>.
/// </summary>
public static class PrincipalApplicationBuilderExtensions
{
    private static readonly object _establishedKey = new();

    /// <summary>
    /// Establishes every request scope's <see cref="ICurrentPrincipal"/> with the
    /// request's <see cref="HttpContext.User"/>.
    /// </summary>
    /// <remarks>
    /// The middleware stores the user it sees, so call it after
    /// <c>UseAuthentication()</c> and <c>UseAuthorization()</c>: authorization can
    /// replace <see cref="HttpContext.User"/> when an endpoint names its own
    /// authentication scheme. A request is established once, so the pipeline can be
    /// re-executed for the same request (as <c>UseExceptionHandler</c> and
    /// <c>UseStatusCodePagesWithReExecute</c> do).
    /// </remarks>
    /// <param name="app">The application builder.</param>
    /// <returns>The application builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException"><c>AddCurrentPrincipal()</c> was not called.</exception>
    public static IApplicationBuilder UseCurrentPrincipal(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        IServiceProviderIsService? registrations = app.ApplicationServices.GetService<IServiceProviderIsService>();
        if (registrations?.IsService(typeof(ICurrentPrincipal)) == false)
        {
            throw new InvalidOperationException(
                "UseCurrentPrincipal() needs ICurrentPrincipal. Call services.AddCurrentPrincipal() when configuring services.");
        }

        return app.Use(EstablishFromHttpContextAsync);
    }

    private static Task EstablishFromHttpContextAsync(HttpContext context, RequestDelegate next)
    {
        if (context.Items.TryAdd(_establishedKey, null))
        {
            context.RequestServices.GetRequiredService<ICurrentPrincipal>().Establish(context.User);
        }

        return next(context);
    }
}
