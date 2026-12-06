using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

// Remembers the token it was called with, so a test can check it was passed through.
internal sealed class RecordingPrincipalSerializer : IPrincipalSerializer
{
    public CancellationToken LastToken { get; private set; }

    public ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        LastToken = cancellationToken;
        return ValueTask.FromResult("recorded");
    }

    public ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default)
    {
        LastToken = cancellationToken;
        return ValueTask.FromResult(TestPrincipals.Authenticated("alice"));
    }
}
