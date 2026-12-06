# ArchPillar.Extensions.Principal — Specification

`ArchPillar.Extensions.Principal` answers one question for the code running inside a
dependency injection scope: **on whose behalf is this execution acting?** It provides a
scoped `ICurrentPrincipal`, the explicit verbs that establish it at an entry point, and a
replaceable serializer that carries a principal across a process or storage boundary.

The optional add-on `ArchPillar.Extensions.Principal.AspNetCore` establishes the principal
for every ASP.NET Core request from `HttpContext.User`.

---

## Overview

A request handler knows its user from `HttpContext.User`. Code further down — a command
handler, an EF Core query filter, a validation rule — usually does not have the
`HttpContext`, and must not depend on ASP.NET Core to get it. Background work has no
`HttpContext` at all, and a command executed in another process has the *calling
service's* identity on its request, not the user's.

This library gives all of that code one dependency, `ICurrentPrincipal`, that means the
same thing everywhere. Whoever starts a unit of work — an ASP.NET Core request, a job
runner, a remote command endpoint, a background loop — establishes the principal once for
that scope. Everything resolved from the scope reads it.

Consumers inside this repository: `Commands` handlers read it for authorization; the
planned remote-execution packages serialize it on the caller and establish it on the
worker; the planned jobs runner stores it with a job and establishes it when the job runs.

## Goals

- **One question, one owner per scope.** A scope has exactly one acting principal, set
  once, by the code that started the scope.
- **Host-independent.** The core package knows nothing about ASP.NET Core, jobs or
  commands. Hosts plug in by establishing the principal.
- **Explicit, never ambient.** The principal is reachable only through dependency
  injection. Nothing is stored in a static, a thread-local or an `AsyncLocal<T>`.
- **Portable.** A principal can be turned into a string and back, so it can travel with a
  remote call or be stored with a queued job. The format is replaceable.
- **Fail fast.** Reading a principal nobody established is a misconfiguration and throws.
  It is never silently treated as anonymous.
- **AOT- and trim-safe.** No runtime reflection; the default serializer uses
  System.Text.Json source generation.

## Non-Goals

- **Not authentication.** ASP.NET Core (or the host) authenticates; this library only
  carries the result.
- **Not authorization.** Deciding what a principal may do stays in application code, for
  example in a command handler's validation.
- **No ambient access.** No `CurrentPrincipal.Current`, no `ClaimsPrincipal.Current`, no
  `Thread.CurrentPrincipal`. See [Why not ambient](#why-not-ambient).
- **No logging or tracing enrichment.** Logging providers and trace exporters are
  singletons and cannot read a scoped service. The entry point that establishes the
  principal can push a user id into a logging scope or a span tag itself; ASP.NET Core and
  OpenTelemetry already offer request enrichment for this.
- **No refresh.** An established principal does not change for the life of its scope; the
  library never refreshes, re-validates or expires it. A custom serializer that stores only
  an id and loads the principal from a database gets current data on every
  deserialization.
- **No signed or encrypted format in this version.** The default JSON is unsigned, so
  whoever can write a job store or a remote payload chooses the principal; protecting those
  channels is the host's job. A JWT-based serializer with optional encryption is a
  candidate add-on; the serializer interface leaves room for it.

---

## The acting principal

The acting principal is a `System.Security.Claims.ClaimsPrincipal`: the base class library
type ASP.NET Core already produces, and the type every claims-aware API accepts. It may
represent a person, a service account, or the system itself.

An **anonymous** caller is a principal whose identities are unauthenticated — exactly what
ASP.NET Core puts in `HttpContext.User` for an anonymous request. Anonymous is a valid,
established principal. **Not established** is different: it means no entry point set a
principal for this scope, and reading it throws.

## Establishing the principal

Only entry points establish the principal, and each scope is established exactly once.

```text
ASP.NET Core request ── UseCurrentPrincipal() ──► request scope (stores HttpContext.User)
job runner ─────────── EstablishPrincipalAsync(serialized) ──► job scope
remote command worker ─ EstablishPrincipalAsync(serialized) ──► dispatch scope
background loop ────── EstablishPrincipal(principal) ──► the scope it creates
parallel fan-out ───── EstablishPrincipal(current.Principal) ──► each new scope
```

There are two ways to establish, both extension methods on the **scope's**
`IServiceProvider`. Either way the scope stores the principal itself, never a reference to
the object it came from:

| Method | Use it when |
|---|---|
| `EstablishPrincipal(ClaimsPrincipal principal)` | You hold the principal: an ASP.NET Core request, background work, a fan-out copying the current principal into a new scope. |
| `EstablishPrincipalAsync(string serializedPrincipal, CancellationToken)` | The principal arrived serialized: a remote call, a stored job. It is deserialized with the scope's own `IPrincipalSerializer`, so a serializer that needs a scoped `DbContext` works. |

Creating the scope stays the caller's job, so there is one way to establish and no second
"create a scope with a principal" path:

```csharp
await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
await scope.ServiceProvider.EstablishPrincipalAsync(job.SerializedPrincipal, cancellationToken);
```

Rules, each enforced rather than documented:

- Establishing a second time in the same scope throws, also when two threads race (the
  holder is set with a compare-and-swap). `EstablishPrincipalAsync` checks before it
  deserializes, so an already-established scope never pays for a database load.
- Establishing on the root provider throws. A principal established on the root would be
  shared by every scope in the process. The check does not rely on the container's scope
  validation, which is usually on only in Development: an internal singleton is injected
  with the root provider, and the establish verbs compare against it. This is guaranteed
  with Microsoft.Extensions.DependencyInjection. A container that hands out a new
  `IServiceProvider` wrapper per resolve (Autofac does) makes the check pass on the root;
  scopes still get their own holder, so nothing leaks between scopes.
- A `null` principal throws.

## Reading the principal

```csharp
public sealed class CancelOrderHandler(ICurrentPrincipal currentPrincipal, OrdersDbContext db)
    : CommandHandlerBase<CancelOrder>
{
    public override Task ValidateAsync(CancelOrder command, IValidationContext context, CancellationToken cancellationToken)
    {
        context.Authorize(currentPrincipal.Principal.IsInRole("orders.cancel"));
        return Task.CompletedTask;
    }

    // HandleAsync omitted
}
```

`ICurrentPrincipal` is scoped. Everything resolved from the same scope sees the same
principal, so a nested command dispatch shares its caller's principal without doing
anything. Work that runs in a **new** scope — a parallel fan-out, a background task —
establishes that scope explicitly, usually by copying `currentPrincipal.Principal`.

Reading after the scope has been disposed throws `ObjectDisposedException`, so a captured
`ICurrentPrincipal` cannot outlive the request it belonged to. Because the scope stores the
principal rather than a reference to the `HttpContext` it came from, a read can never
observe another request — even one that races the scope's disposal returns this scope's
own principal.

## Serialization

`IPrincipalSerializer` turns a principal into a string and back. It is asynchronous in
both directions because a custom implementation may read a database.

The default, `JsonPrincipalSerializer`, writes the claims grouped by identity:

```json
{
  "identities": [
    {
      "authenticationType": "Bearer",
      "nameClaimType": "name",
      "roleClaimType": "role",
      "claims": [
        { "type": "sub", "value": "42" },
        { "type": "role", "value": "admin" },
        { "type": "age", "value": "30", "valueType": "http://www.w3.org/2001/XMLSchema#integer", "issuer": "https://login.example" }
      ]
    }
  ]
}
```

- Members equal to their default are omitted: `authenticationType` when `null`,
  `nameClaimType` / `roleClaimType` when they are `ClaimsIdentity`'s defaults, `valueType`
  when it is `ClaimValueTypes.String`, `issuer` when it is `ClaimsIdentity.DefaultIssuer`,
  `originalIssuer` when it equals `issuer`.
- Reading ignores unknown members and fills the omitted ones above with their defaults, so
  a newer writer and an older reader interoperate. `identities`, `claims`, and each claim's
  `type` and `value` are always written and required on read: JSON in any other shape — an
  empty object, a JWT payload, PascalCase names — is a `FormatException`, never an empty
  principal.
- Not serialized: `ClaimsIdentity.Label`, `ClaimsIdentity.Actor`,
  `ClaimsIdentity.BootstrapContext` (it can hold the raw token) and `Claim.Properties`.
- The format is JSON, which this library owns, rather than the runtime's binary
  `ClaimsPrincipal.WriteTo` format, which belongs to the runtime and would tie a writer and
  a reader to compatible runtime versions.

A custom serializer can store only a stable id and load the principal when deserializing.
It is registered with `AddCurrentPrincipal<TSerializer>()`, which registers it as scoped,
and it is always resolved from the scope being established.

## ASP.NET Core add-on

`ArchPillar.Extensions.Principal.AspNetCore` adds one middleware:

```csharp
builder.Services.AddCurrentPrincipal();

WebApplication app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseCurrentPrincipal();
```

For each request it establishes the request scope with `HttpContext.User` as the middleware
sees it, and stores that principal; nothing keeps a reference to the `HttpContext`. So it
belongs after `UseAuthentication()` and `UseAuthorization()`: authorization replaces
`HttpContext.User` when an endpoint names its own authentication scheme, and the stored
principal has to be the final one. `UseCurrentPrincipal` throws at startup if
`AddCurrentPrincipal` was not called.

The middleware establishes a request once and skips itself when the pipeline runs again for
the same request — `UseExceptionHandler` and `UseStatusCodePagesWithReExecute` re-execute
the rest of the pipeline with the same `HttpContext` and the same request scope.

## Why not ambient

The obvious alternative is an ambient principal — `ClaimsPrincipal.Current`, which reads
`Thread.CurrentPrincipal`, or an `AsyncLocal<T>` of our own — so that any code, including
static helpers and logging, can read it. On .NET Core `Thread.CurrentPrincipal` does flow
correctly with `async` code; that old objection is gone. The ones that remain:

- **A copy with no owner.** In ASP.NET Core, `HttpContext.User` owns the user. An ambient
  copy can be set by any code at any point and is inherited by every flow, so nothing says
  when it was taken or whether it still agrees. A scope's principal is taken at one defined
  point, the entry point, and cannot be reassigned.
- **Not every interaction is a request.** A SignalR connection or Blazor Server circuit
  spans many interactions; an ambient value set when it opened goes stale.
- **Globally writable.** Any code can assign `Thread.CurrentPrincipal`, and
  `ClaimsPrincipal.ClaimsPrincipalSelector` is a process-wide hook any library can replace.
- **Hidden dependency.** Code that reads it does not declare that it needs a principal.
- **Leaks into fire-and-forget work,** which keeps acting as the user after the request
  ends.

A scoped service avoids all five, at one cost: code that is not resolved from a scope
cannot see the principal. That is intended. Static helpers should be pure algorithms, and
anything that acts on behalf of someone should say so in its constructor.

---

## API Surface

Package `ArchPillar.Extensions.Principal` — namespace `ArchPillar.Extensions.Principal`.

```csharp
public interface ICurrentPrincipal
{
    ClaimsPrincipal Principal { get; }
}

public interface IPrincipalSerializer
{
    ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default);
}

public sealed class JsonPrincipalSerializer : IPrincipalSerializer
{
    // see Serialization
}

public static class PrincipalServiceCollectionExtensions
{
    public static IServiceCollection AddCurrentPrincipal(this IServiceCollection services);

    public static IServiceCollection AddCurrentPrincipal<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TSerializer>(
        this IServiceCollection services)
        where TSerializer : class, IPrincipalSerializer;
}

public static class PrincipalServiceProviderExtensions
{
    public static void EstablishPrincipal(this IServiceProvider scopedServices, ClaimsPrincipal principal);

    public static ValueTask EstablishPrincipalAsync(
        this IServiceProvider scopedServices,
        string serializedPrincipal,
        CancellationToken cancellationToken = default);
}
```

`AddCurrentPrincipal()` registers `ICurrentPrincipal` (scoped) and, unless a serializer is
already registered, `JsonPrincipalSerializer` (singleton). `AddCurrentPrincipal<TSerializer>()`
registers the same and replaces the serializer with a scoped `TSerializer`, whichever order
the two are called in. It is the one documented way to replace the serializer.

Package `ArchPillar.Extensions.Principal.AspNetCore` — the extension lives in
`Microsoft.AspNetCore.Builder`, following `Localization.AspNetCore`.

```csharp
public static class PrincipalApplicationBuilderExtensions
{
    public static IApplicationBuilder UseCurrentPrincipal(this IApplicationBuilder app);
}
```

Both packages target `net8.0;net9.0;net10.0` and are `IsTrimmable` and `IsAotCompatible`.

## Error philosophy

| Situation | Outcome |
|---|---|
| Reading `ICurrentPrincipal.Principal` before anything established it | `InvalidOperationException` naming the fixes (`UseCurrentPrincipal()` in ASP.NET Core; `EstablishPrincipal` after creating a scope). |
| Establishing twice in one scope | `InvalidOperationException`. |
| Establishing on the root provider | `InvalidOperationException`. |
| Establishing without `AddCurrentPrincipal()` | `InvalidOperationException` naming the missing call. |
| `UseCurrentPrincipal()` without `AddCurrentPrincipal()` | `InvalidOperationException` at startup, with any container that implements `IServiceProviderIsService` (Microsoft.Extensions.DependencyInjection does); otherwise on the first request. |
| A `null` principal | `ArgumentNullException`. |
| Reading after the scope was disposed | `ObjectDisposedException`. |
| Deserializing a string that is not a valid serialized principal | `FormatException`. Never an anonymous principal. |

## What this library deliberately does not do

- It does not authenticate, and it does not authorize.
- It does not expose the principal through any static or ambient member.
- It does not write the principal into logs or traces.
- It does not refresh, re-validate or expire an established principal.
- It does not sign or encrypt the serialized form.
- It does not establish the principal for SignalR hubs or Blazor Server circuits; those
  need their own adapters when the need is real.
