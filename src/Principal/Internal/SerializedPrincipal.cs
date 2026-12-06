using System.Security.Claims;

namespace ArchPillar.Extensions.Principal.Internal;

internal sealed record SerializedPrincipal(IReadOnlyList<SerializedIdentity?>? Identities)
{
    public static SerializedPrincipal From(ClaimsPrincipal principal)
    {
        return new SerializedPrincipal([.. principal.Identities.Select(SerializedIdentity.From)]);
    }

    public ClaimsPrincipal ToClaimsPrincipal()
    {
        if (Identities is null)
        {
            throw new FormatException("A serialized principal must have an 'identities' array.");
        }

        var identities = new List<ClaimsIdentity>(Identities.Count);
        foreach (SerializedIdentity? identity in Identities)
        {
            if (identity is null)
            {
                throw new FormatException("A serialized identity must not be null.");
            }

            identities.Add(identity.ToClaimsIdentity());
        }

        return new ClaimsPrincipal(identities);
    }
}
