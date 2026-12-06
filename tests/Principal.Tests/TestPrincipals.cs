using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

internal static class TestPrincipals
{
    public static ClaimsPrincipal Authenticated(string name, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, name) };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }
}
