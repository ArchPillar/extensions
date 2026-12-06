using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Principal.Internal;

// Registered as a singleton, so Microsoft.Extensions.DependencyInjection injects its root
// provider. Refuses to establish a principal on the root, where every scope would share it.
internal sealed class RootScopeGuard(IServiceProvider root)
{
    public void ThrowIfRoot(IServiceProvider services)
    {
        if (ReferenceEquals(root, services.GetService<IServiceProvider>()))
        {
            throw new InvalidOperationException(
                "A principal can only be established on a scope, never on the root service provider, "
                + "where it would be shared by every scope. Create a scope and establish the principal on it.");
        }
    }
}
