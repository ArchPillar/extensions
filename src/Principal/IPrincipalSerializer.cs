using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

/// <summary>
/// Turns a principal into a string and back, so it can travel with a remote call
/// or be stored with a queued job.
/// </summary>
/// <remarks>
/// <para>
/// The default implementation is <see cref="JsonPrincipalSerializer"/>, which
/// writes the claims. A custom implementation may instead write only a stable id
/// and load the principal when deserializing, for example from a database.
/// </para>
/// <para>
/// The serializer is always resolved from the scope being established, so an
/// implementation registered as scoped can depend on scoped services such as a
/// <c>DbContext</c>.
/// </para>
/// </remarks>
public interface IPrincipalSerializer
{
    /// <summary>Serializes <paramref name="principal"/> to a string.</summary>
    /// <param name="principal">The principal to serialize.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The serialized principal.</returns>
    public ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    /// <summary>Restores a principal from a string produced by <see cref="SerializeAsync"/>.</summary>
    /// <param name="serializedPrincipal">The serialized principal.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The restored principal.</returns>
    /// <exception cref="FormatException">
    /// <paramref name="serializedPrincipal"/> is not a valid serialized principal.
    /// </exception>
    public ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default);
}
