using System.Diagnostics.CodeAnalysis;
using ArchPillar.Extensions.Principal.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// <see cref="IServiceCollection"/> extensions that register
/// <see cref="ICurrentPrincipal"/> and its <see cref="IPrincipalSerializer"/>.
/// </summary>
public static class PrincipalServiceCollectionExtensions
{
    /// <summary>
    /// Registers the scoped <see cref="ICurrentPrincipal"/> and, unless a serializer
    /// is already registered, <see cref="JsonPrincipalSerializer"/> as the
    /// <see cref="IPrincipalSerializer"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddCurrentPrincipal(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<RootScopeGuard>();
        services.TryAddScoped<CurrentPrincipal>();
        services.TryAddScoped<ICurrentPrincipal>(static scoped => scoped.GetRequiredService<CurrentPrincipal>());
        services.TryAddSingleton<IPrincipalSerializer, JsonPrincipalSerializer>();

        return services;
    }

    /// <summary>
    /// Registers the scoped <see cref="ICurrentPrincipal"/> with
    /// <typeparamref name="TSerializer"/> as the scoped <see cref="IPrincipalSerializer"/>,
    /// replacing any serializer registered before or after this call by
    /// <see cref="AddCurrentPrincipal(IServiceCollection)"/>.
    /// </summary>
    /// <remarks>
    /// The serializer is scoped so it can depend on scoped services, such as a
    /// <c>DbContext</c> that loads the principal by id.
    /// </remarks>
    /// <typeparam name="TSerializer">The serializer implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddCurrentPrincipal<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSerializer>(
        this IServiceCollection services)
        where TSerializer : class, IPrincipalSerializer
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddCurrentPrincipal();
        services.Replace(ServiceDescriptor.Scoped<IPrincipalSerializer, TSerializer>());

        return services;
    }
}
