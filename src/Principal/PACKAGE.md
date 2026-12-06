# ArchPillar.Extensions.Principal

The principal the current execution acts on behalf of, as a scoped dependency injection service. AOT/trim-safe; the only dependency is `Microsoft.Extensions.DependencyInjection.Abstractions`.

## Why?

A request handler knows its user from `HttpContext.User`, but the code below it — a command handler, a validation rule, an EF Core query filter — usually does not have the `HttpContext`, and should not depend on ASP.NET Core to get it. Background work has no `HttpContext` at all.

The usual fixes are ambient: `ClaimsPrincipal.Current`, `Thread.CurrentPrincipal`, or an `AsyncLocal<T>`. They work until a static copy drifts from `HttpContext.User`, a background task keeps acting as a user after the request ended, or some library replaces the process-wide hook. This package takes the other road: `ICurrentPrincipal` is a **scoped service**. Whoever starts a unit of work establishes the principal once for its scope; everything resolved from that scope reads it, and anything that needs a principal says so in its constructor.

## Quick Start

```csharp
services.AddCurrentPrincipal();

// Wherever a unit of work starts: create a scope, then establish its principal.
await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(principal);

// Anywhere inside that scope:
public sealed class ArchiveOrderHandler(ICurrentPrincipal currentPrincipal)
{
    public bool CanArchive() => currentPrincipal.Principal.IsInRole("orders.archive");
}
```

In ASP.NET Core, add the `ArchPillar.Extensions.Principal.AspNetCore` package and call `app.UseCurrentPrincipal()`: every request scope is then established from `HttpContext.User`.

## Establishing a scope

`ICurrentPrincipal.Establish(ClaimsPrincipal)` is the one way to establish, called by the code that started the scope; everything else only reads `Principal`. A principal that arrived serialized, with a remote call or a stored job, is deserialized first with the scope's `IPrincipalSerializer`.

A scope is established once: establishing twice and reading a principal nobody established both throw. To act as someone else, start a new scope.

## Serialization

`IPrincipalSerializer` turns a principal into a string and back. The default, `JsonPrincipalSerializer`, writes the claims grouped by identity. Replace it with `AddCurrentPrincipal<TSerializer>()` — for example with one that stores only a user id and loads the principal from your database. It is resolved from the scope being established, so it may depend on a scoped `DbContext`.

## Documentation

Full documentation — getting started, every feature, production recommendations, and the design spec — lives in the GitHub repo under [docs/principal/](https://github.com/ArchPillar/extensions/tree/main/docs/principal).

## License

MIT — see the bundled `LICENSE` file.
