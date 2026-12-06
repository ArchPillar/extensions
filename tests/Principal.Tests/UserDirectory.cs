using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

// Stands in for a scoped user store such as a DbContext.
internal sealed class UserDirectory
{
    private readonly Dictionary<string, ClaimsPrincipal> _users = new()
    {
        ["42"] = TestPrincipals.Authenticated("alice", "admin"),
    };

    public ClaimsPrincipal Find(string id) => _users[id];
}
