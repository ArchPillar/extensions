using System.Security.Claims;

namespace ArchPillar.Extensions.Principal;

public class JsonPrincipalSerializerTests
{
    private readonly JsonPrincipalSerializer _serializer = new();

    [Fact]
    public async Task SerializeAsync_Principal_WritesClaimsGroupedByIdentityAsync()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim("sub", "42"),
                new Claim("role", "admin"),
                new Claim("age", "30", ClaimValueTypes.Integer, "https://login.example"),
            ],
            "Bearer",
            "name",
            "role");

        var json = await _serializer.SerializeAsync(new ClaimsPrincipal(identity));

        Assert.Equal(
            """{"identities":[{"authenticationType":"Bearer","nameClaimType":"name","roleClaimType":"role","claims":[{"type":"sub","value":"42"},{"type":"role","value":"admin"},{"type":"age","value":"30","valueType":"http://www.w3.org/2001/XMLSchema#integer","issuer":"https://login.example"}]}]}""",
            json);
    }

    [Fact]
    public async Task SerializeAsync_DefaultValues_AreOmittedAsync()
    {
        var json = await _serializer.SerializeAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "42")])));

        Assert.Equal("""{"identities":[{"claims":[{"type":"sub","value":"42"}]}]}""", json);
    }

    [Fact]
    public async Task SerializeAsync_NullPrincipal_ThrowsAsync()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => _serializer.SerializeAsync(null!).AsTask());
    }

    [Fact]
    public async Task DeserializeAsync_NullString_ThrowsAsync()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => _serializer.DeserializeAsync(null!).AsTask());
    }

    [Fact]
    public async Task DeserializeAsync_SerializedPrincipal_RestoresIdentityAndClaimsAsync()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim("name", "alice"),
                new Claim("role", "admin"),
                new Claim("age", "30", ClaimValueTypes.Integer, "https://login.example", "https://upstream.example"),
            ],
            "Bearer",
            "name",
            "role");

        ClaimsPrincipal restored = await RoundTripAsync(new ClaimsPrincipal(identity));

        ClaimsIdentity restoredIdentity = Assert.Single(restored.Identities);
        Assert.Equal("Bearer", restoredIdentity.AuthenticationType);
        Assert.Equal("name", restoredIdentity.NameClaimType);
        Assert.Equal("role", restoredIdentity.RoleClaimType);
        Assert.Equal("alice", restored.Identity?.Name);
        Assert.True(restored.IsInRole("admin"));
        Assert.Equal(Describe(identity.Claims), Describe(restoredIdentity.Claims));
    }

    [Fact]
    public async Task DeserializeAsync_AnonymousPrincipal_StaysUnauthenticatedAsync()
    {
        ClaimsPrincipal restored = await RoundTripAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        ClaimsIdentity identity = Assert.Single(restored.Identities);
        Assert.False(identity.IsAuthenticated);
        Assert.Empty(identity.Claims);
    }

    [Fact]
    public async Task DeserializeAsync_PrincipalWithoutIdentities_HasNoIdentitiesAsync()
    {
        ClaimsPrincipal restored = await RoundTripAsync(new ClaimsPrincipal());

        Assert.Empty(restored.Identities);
    }

    [Fact]
    public async Task DeserializeAsync_SeveralIdentities_KeepsThemInOrderAsync()
    {
        var principal = new ClaimsPrincipal(
        [
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "Cookies"),
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "orders-service")], "Certificate"),
        ]);

        ClaimsPrincipal restored = await RoundTripAsync(principal);

        Assert.Equal(["Cookies", "Certificate"], restored.Identities.Select(identity => identity.AuthenticationType));
        Assert.Equal(["alice", "orders-service"], restored.Identities.Select(identity => identity.Name));
    }

    [Fact]
    public async Task DeserializeAsync_OmittedMembers_UseDefaultsAsync()
    {
        ClaimsPrincipal restored = await _serializer.DeserializeAsync("""{"identities":[{"claims":[{"type":"sub","value":"42"}]}]}""");

        ClaimsIdentity identity = Assert.Single(restored.Identities);
        Assert.Null(identity.AuthenticationType);
        Assert.Equal(ClaimsIdentity.DefaultNameClaimType, identity.NameClaimType);
        Assert.Equal(ClaimsIdentity.DefaultRoleClaimType, identity.RoleClaimType);
        Claim claim = Assert.Single(identity.Claims);
        Assert.Equal(ClaimValueTypes.String, claim.ValueType);
        Assert.Equal(ClaimsIdentity.DefaultIssuer, claim.Issuer);
        Assert.Equal(ClaimsIdentity.DefaultIssuer, claim.OriginalIssuer);
    }

    [Fact]
    public async Task DeserializeAsync_UnknownMembers_AreIgnoredAsync()
    {
        ClaimsPrincipal restored = await _serializer.DeserializeAsync(
            """{"version":2,"identities":[{"tenant":"t1","claims":[{"type":"sub","value":"42","confidence":0.9}]}]}""");

        Assert.Equal("42", restored.FindFirst("sub")?.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"sub":"42","role":"admin"}""")]
    [InlineData("""{"Identities":[{"Claims":[{"Type":"sub","Value":"42"}]}]}""")]
    [InlineData("""{"identities":"x"}""")]
    [InlineData("""{"identities":null}""")]
    [InlineData("""{"identities":[{"authenticationType":"Bearer"}]}""")]
    [InlineData("""{"identities":[null]}""")]
    [InlineData("""{"identities":[{"claims":[null]}]}""")]
    [InlineData("""{"identities":[{"claims":[{"value":"42"}]}]}""")]
    [InlineData("""{"identities":[{"claims":[{"type":"sub"}]}]}""")]
    public async Task DeserializeAsync_InvalidInput_ThrowsFormatExceptionAsync(string serialized)
    {
        await Assert.ThrowsAsync<FormatException>(() => _serializer.DeserializeAsync(serialized).AsTask());
    }

    [Fact]
    public async Task SerializeAsync_IdentityStateBeyondClaims_IsNotWrittenAsync()
    {
        var claim = new Claim("sub", "42");
        claim.Properties["note"] = "claim-property";
        var identity = new ClaimsIdentity([claim], "Bearer")
        {
            BootstrapContext = "raw-token",
            Label = "identity-label",
            Actor = new ClaimsIdentity([new Claim("sub", "actor-subject")]),
        };

        var json = await _serializer.SerializeAsync(new ClaimsPrincipal(identity));

        Assert.DoesNotContain("raw-token", json, StringComparison.Ordinal);
        Assert.DoesNotContain("identity-label", json, StringComparison.Ordinal);
        Assert.DoesNotContain("actor-subject", json, StringComparison.Ordinal);
        Assert.DoesNotContain("claim-property", json, StringComparison.Ordinal);
    }

    private async Task<ClaimsPrincipal> RoundTripAsync(ClaimsPrincipal principal)
    {
        var json = await _serializer.SerializeAsync(principal);
        return await _serializer.DeserializeAsync(json);
    }

    private static string[] Describe(IEnumerable<Claim> claims)
    {
        return [.. claims.Select(claim => $"{claim.Type}|{claim.Value}|{claim.ValueType}|{claim.Issuer}|{claim.OriginalIssuer}")];
    }
}
