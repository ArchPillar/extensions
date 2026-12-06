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
    /// <param name="scopedServices">The scope's service provider.</param>
    /// <param name="principal">The acting principal.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="scopedServices"/> is the root provider, the scope already has
    /// a principal, or <c>AddCurrentPrincipal()</c> was not called.
    /// </exception>
    public static void EstablishPrincipal(this IServiceProvider scopedServices, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(scopedServices);
        ArgumentNullException.ThrowIfNull(principal);

        ResolveScopePrincipal(scopedServices).Establish(principal);
    }

    /// <summary>
    /// Deserializes <paramref name="serializedPrincipal"/> with the scope's
    /// <see cref="IPrincipalSerializer"/> and establishes the result as the acting
    /// principal of the scope.
    /// </summary>
    /// <param name="scopedServices">The scope's service provider.</param>
    /// <param name="serializedPrincipal">A principal produced by <see cref="IPrincipalSerializer.SerializeAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the principal is established.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="scopedServices"/> is the root provider, the scope already has
    /// a principal, or <c>AddCurrentPrincipal()</c> was not called.
    /// </exception>
    /// <exception cref="FormatException">
    /// <paramref name="serializedPrincipal"/> is not a valid serialized principal.
    /// </exception>
    public static ValueTask EstablishPrincipalAsync(
        this IServiceProvider scopedServices,
        string serializedPrincipal,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scopedServices);
        ArgumentNullException.ThrowIfNull(serializedPrincipal);

        CurrentPrincipal currentPrincipal = ResolveScopePrincipal(scopedServices);
        currentPrincipal.ThrowIfEstablished();
        IPrincipalSerializer serializer = scopedServices.GetRequiredService<IPrincipalSerializer>();

        return EstablishDeserializedAsync(currentPrincipal, serializer, serializedPrincipal, cancellationToken);
    }

    private static async ValueTask EstablishDeserializedAsync(
        CurrentPrincipal currentPrincipal,
        IPrincipalSerializer serializer,
        string serializedPrincipal,
        CancellationToken cancellationToken)
    {
        ClaimsPrincipal principal = await serializer.DeserializeAsync(serializedPrincipal, cancellationToken).ConfigureAwait(false);
        currentPrincipal.Establish(principal);
    }

    private static CurrentPrincipal ResolveScopePrincipal(IServiceProvider scopedServices)
    {
        CurrentPrincipal currentPrincipal = scopedServices.GetService<CurrentPrincipal>()
            ?? throw new InvalidOperationException(
                "ICurrentPrincipal is not registered. Call services.AddCurrentPrincipal() when configuring services.");

        scopedServices.GetRequiredService<RootScopeGuard>().ThrowIfRoot(scopedServices);

        return currentPrincipal;
    }
}
