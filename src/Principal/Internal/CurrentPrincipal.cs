using System.Security.Claims;

namespace ArchPillar.Extensions.Principal.Internal;

internal sealed class CurrentPrincipal : ICurrentPrincipal, IDisposable
{
    private ClaimsPrincipal? _principal;
    private bool _disposed;

    public ClaimsPrincipal Principal
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _principal ?? throw new InvalidOperationException(
                "No principal has been established for this scope. In ASP.NET Core, call app.UseCurrentPrincipal(); "
                + "elsewhere, call EstablishPrincipal on the scope's IServiceProvider right after creating the scope.");
        }
    }

    public void ThrowIfEstablished()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_principal is not null)
        {
            throw AlreadyEstablished();
        }
    }

    public void Establish(ClaimsPrincipal principal)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Interlocked.CompareExchange(ref _principal, principal, null) is not null)
        {
            throw AlreadyEstablished();
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private static InvalidOperationException AlreadyEstablished()
    {
        return new InvalidOperationException(
            "A principal has already been established for this scope. "
            + "A scope is established once, by the code that started it.");
    }
}
