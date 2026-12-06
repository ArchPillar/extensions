using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// A custom serializer that stores only the user's id and loads the principal
/// from a scoped store when deserializing.
/// </summary>
internal sealed class DirectoryPrincipalSerializer(UserDirectory directory) : IPrincipalSerializer
{
    public ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(principal.FindFirst("id")?.Value ?? throw new InvalidOperationException("No id claim."));
    }

    public ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(directory.Find(serializedPrincipal));
    }
}
