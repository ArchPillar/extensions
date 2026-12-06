using System.Security.Claims;

namespace ArchPillar.Extensions.Principal.Internal;

internal sealed record SerializedIdentity(
    string? AuthenticationType,
    string? NameClaimType,
    string? RoleClaimType,
    IReadOnlyList<SerializedClaim?>? Claims)
{
    public static SerializedIdentity From(ClaimsIdentity identity)
    {
        return new SerializedIdentity(
            identity.AuthenticationType,
            identity.NameClaimType == ClaimsIdentity.DefaultNameClaimType ? null : identity.NameClaimType,
            identity.RoleClaimType == ClaimsIdentity.DefaultRoleClaimType ? null : identity.RoleClaimType,
            [.. identity.Claims.Select(SerializedClaim.From)]);
    }

    public ClaimsIdentity ToClaimsIdentity()
    {
        if (Claims is null)
        {
            throw new FormatException("A serialized identity must have a 'claims' array.");
        }

        var claims = new List<Claim>(Claims.Count);
        foreach (SerializedClaim? claim in Claims)
        {
            if (claim is null)
            {
                throw new FormatException("A serialized claim must not be null.");
            }

            claims.Add(claim.ToClaim());
        }

        return new ClaimsIdentity(claims, AuthenticationType, NameClaimType, RoleClaimType);
    }
}
