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
                + "elsewhere, call ICurrentPrincipal.Establish right after creating the scope.");
        }
    }

    public void Establish(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_principal is not null)
        {
            throw new InvalidOperationException(
                "A principal has already been established for this scope. "
                + "A scope is established once, by the code that started it; to act as someone else, start a new scope.");
        }

        _principal = principal;
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
