using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// The principal the current execution acts on behalf of: a person, a service
/// account, or the system. Scoped — everything resolved from one scope sees the
/// same principal.
/// </summary>
/// <remarks>
/// The principal is established once per scope by the code that started the
/// scope, through
/// <see cref="PrincipalServiceProviderExtensions.EstablishPrincipal(IServiceProvider, ClaimsPrincipal)"/>
/// or one of its overloads. In ASP.NET Core, the
/// <c>ArchPillar.Extensions.Principal.AspNetCore</c> add-on does this for every
/// request.
/// </remarks>
public interface ICurrentPrincipal
{
    /// <summary>
    /// Gets the acting principal. An anonymous caller is a principal whose
    /// identities are unauthenticated.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No principal has been established for this scope.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The scope has been disposed.</exception>
    public ClaimsPrincipal Principal { get; }
}
