# Recommendations

Production patterns for `ArchPillar.Extensions.Principal`.

## Establish only at entry points

The principal belongs to whoever started the unit of work: the ASP.NET Core pipeline, a job runner, a message consumer, a background loop. Establish it there, right after creating the scope, and nowhere else. Code further down reads `ICurrentPrincipal`; it never establishes one. Because a scope is established once and a second attempt throws, a handler cannot quietly switch who it acts for — to act as someone else, start a new scope and establish that.

## Give background work an explicit principal

Background work has no user, but it still acts for *someone*. Establish a principal that names it, so audit columns, logs and authorization checks see a real identity rather than failing or guessing:

```csharp
private static readonly ClaimsPrincipal _system =
    new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "nightly-report")], "System"));
```

## Copy the principal into new scopes deliberately

Nested work in the same scope shares the principal automatically. Work in a **new** scope does not, by design — there is no ambient fallback. When you fan out into separate scopes, pass the principal on:

```csharp
await using AsyncServiceScope branch = scopeFactory.CreateAsyncScope();
branch.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(currentPrincipal.Principal);
```

## Do not capture `ICurrentPrincipal` beyond its scope

`ICurrentPrincipal` is scoped. A singleton, a cached delegate, or a fire-and-forget task that holds on to it will throw `ObjectDisposedException` once the scope ends. Read the `ClaimsPrincipal` while the scope is alive, or hand the work its own scope.

## Call `UseCurrentPrincipal()` after `UseAuthorization()`

The middleware stores `HttpContext.User` as it sees it. Authorization replaces `HttpContext.User` when an endpoint names its own authentication scheme, so a middleware placed before `UseAuthorization()` would store the user from before that replacement — often the anonymous one. Place it after both `UseAuthentication()` and `UseAuthorization()`.

## Treat a serialized principal as trusted input only

The default JSON is not signed. Whoever can write the payload — a job row, a remote request body — chooses the principal it restores to. Accept serialized principals only over channels you already trust: an authenticated service-to-service call, a job store only your application writes.

## Choose the serializer by how long the principal waits

The default JSON serializer carries the claims themselves. That is right for a remote call, where the principal is used within moments. For queued work that may run hours later, a principal frozen at enqueue time keeps roles the user may since have lost. Store an id instead, and load the principal when the work runs — see [Custom serializers](features.md#custom-serializers).

## Keep forwarded principals small

A serialized principal often travels in a header or a database row. Principals with hundreds of group claims can exceed header limits. Project the principal down to what the receiving side needs before you serialize it, or use an id-based serializer.

## Never put secrets in claims

The default serializer writes every claim verbatim. It deliberately skips `ClaimsIdentity.BootstrapContext`, where authentication handlers keep the raw token, but it cannot tell a token you stored *as a claim* from any other value. Keep access tokens, refresh tokens and API keys out of the claims of a principal you serialize.

## Enrich logs and traces at the entry point

Logging providers and trace exporters are singletons, so they cannot read a scoped `ICurrentPrincipal`. The entry point that establishes the principal is the place to add a user id to a logging scope or a span tag — and in ASP.NET Core, the built-in request logging and OpenTelemetry enrichment already offer this. A user id is personal data; add it deliberately.
