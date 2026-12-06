using System.Security.Claims;
using System.Text.Json;
using ArchPillar.Extensions.Principal.Internal;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// The default <see cref="IPrincipalSerializer"/>: writes the principal's claims as
/// JSON, grouped by identity.
/// </summary>
/// <remarks>
/// <para>
/// Members equal to their default are omitted, and reading ignores unknown members
/// and fills the omitted ones with their defaults, so a newer writer and an older
/// reader interoperate. <c>identities</c>, <c>claims</c>, and each claim's
/// <c>type</c> and <c>value</c> are required; JSON in any other shape is a
/// <see cref="FormatException"/>, never an empty principal.
/// </para>
/// <para>
/// Only identities and their claims are written. <see cref="ClaimsIdentity.Label"/>,
/// <see cref="ClaimsIdentity.Actor"/>, <see cref="ClaimsIdentity.BootstrapContext"/>
/// (which can hold the raw token) and <see cref="Claim.Properties"/> are not.
/// </para>
/// </remarks>
public sealed class JsonPrincipalSerializer : IPrincipalSerializer
{
    /// <inheritdoc/>
    public ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var json = JsonSerializer.Serialize(SerializedPrincipal.From(principal), PrincipalJsonContext.Default.SerializedPrincipal);
        return ValueTask.FromResult(json);
    }

    /// <inheritdoc/>
    public ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serializedPrincipal);

        return ValueTask.FromResult(Parse(serializedPrincipal).ToClaimsPrincipal());
    }

    private static SerializedPrincipal Parse(string serializedPrincipal)
    {
        try
        {
            return JsonSerializer.Deserialize(serializedPrincipal, PrincipalJsonContext.Default.SerializedPrincipal)
                ?? throw new FormatException("The serialized principal is null.");
        }
        catch (JsonException exception)
        {
            throw new FormatException("The serialized principal is not JSON in the expected shape.", exception);
        }
    }
}
