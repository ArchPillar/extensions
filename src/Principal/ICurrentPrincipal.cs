using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// The principal the current execution acts on behalf of: a person, a service
/// account, or the system. Scoped — everything resolved from one scope sees the
/// same principal.
/// </summary>
/// <remarks>
/// The principal is established once per scope, with <see cref="Establish"/>, by
/// the code that started the scope. In ASP.NET Core, the
/// <c>ArchPillar.Extensions.Principal.AspNetCore</c> add-on does this for every
/// request. Everything else only reads <see cref="Principal"/>.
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

    /// <summary>
    /// Establishes <paramref name="principal"/> as the acting principal of the scope.
    /// Called once, by the code that started the scope, before anything reads it.
    /// </summary>
    /// <remarks>
    /// A scope acts for one principal from start to end. To act as someone else,
    /// start a new scope and establish it there.
    /// </remarks>
    /// <param name="principal">The acting principal.</param>
    /// <exception cref="InvalidOperationException">The scope already has a principal.</exception>
    /// <exception cref="ObjectDisposedException">The scope has been disposed.</exception>
    public void Establish(ClaimsPrincipal principal);
}
