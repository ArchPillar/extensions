namespace Microsoft.AspNetCore.Builder;

// A container that does not implement IServiceProviderIsService, so it cannot answer
// whether a service is registered.
internal sealed class EmptyServiceProvider : IServiceProvider
{
    public object? GetService(Type serviceType)
    {
        return null;
    }
}
