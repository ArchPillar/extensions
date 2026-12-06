using System.Security.Claims;

namespace ArchPillar.Extensions.Principal.Internal;

internal sealed record SerializedClaim(string? Type, string? Value, string? ValueType, string? Issuer, string? OriginalIssuer)
{
    public static SerializedClaim From(Claim claim)
    {
        return new SerializedClaim(
            claim.Type,
            claim.Value,
            claim.ValueType == ClaimValueTypes.String ? null : claim.ValueType,
            claim.Issuer == ClaimsIdentity.DefaultIssuer ? null : claim.Issuer,
            claim.OriginalIssuer == claim.Issuer ? null : claim.OriginalIssuer);
    }

    public Claim ToClaim()
    {
        if (Type is null || Value is null)
        {
            throw new FormatException("A serialized claim must have a type and a value.");
        }

        return new Claim(Type, Value, ValueType, Issuer, OriginalIssuer);
    }
}
