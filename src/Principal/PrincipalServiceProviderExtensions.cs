using System.Security.Claims;
using ArchPillar.Extensions.Principal.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// Establishes the <see cref="ICurrentPrincipal"/> of a scope. Called once per
/// scope, by the code that started the scope.
/// </summary>
public static class PrincipalServiceProviderExtensions
{
    /// <summary>
    /// Establishes <paramref name="principal"/> as the acting principal of the scope.
    /// </summary>
    /// <remarks>
    /// Call it on a scope's provider, never on the root provider, where every
    /// resolution outside a scope would share the principal. Scope validation, on
    /// by default in the Development environment, rejects the root provider.
    /// </remarks>
    /// <param name="scopedServices">The scope's service provider.</param>
    /// <param name="principal">The acting principal.</param>
    /// <exception cref="InvalidOperationException">
    /// The scope already has a principal, or <c>AddCurrentPrincipal()</c> was not called.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The scope has been disposed.</exception>
    public static void EstablishPrincipal(this IServiceProvider scopedServices, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(scopedServices);
        ArgumentNullException.ThrowIfNull(principal);

        CurrentPrincipal currentPrincipal = scopedServices.GetService<CurrentPrincipal>()
            ?? throw new InvalidOperationException(
                "ICurrentPrincipal is not registered. Call services.AddCurrentPrincipal() when configuring services.");

        currentPrincipal.Establish(principal);
    }
}
