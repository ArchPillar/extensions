using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// Stands in for a scoped user store such as a <c>DbContext</c>.
/// </summary>
internal sealed class UserDirectory
{
    private readonly Dictionary<string, ClaimsPrincipal> _users = new()
    {
        ["42"] = TestPrincipals.Authenticated("alice", "admin"),
    };

    public ClaimsPrincipal Find(string id) => _users[id];
}
