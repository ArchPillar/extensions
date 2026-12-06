# ArchPillar.Extensions.Principal

The principal the current execution acts on behalf of — a person, a service account, or the system — as a **scoped** dependency injection service. Whoever starts a unit of work establishes it once; everything resolved from that scope reads it through `ICurrentPrincipal`.

## Why?

A request handler knows its user from `HttpContext.User`. The code below it — a command handler, a validation rule, an EF Core query filter — usually does not have the `HttpContext`, and should not depend on ASP.NET Core to get it. Background jobs have no `HttpContext` at all, and a command executed in another process has the *calling service* on its request, not the user.

The usual answer is ambient state: `ClaimsPrincipal.Current`, `Thread.CurrentPrincipal`, or an `AsyncLocal<T>`. Ambient state lets any code reach the user, but it brings a copy of the user that any code can set and every async flow inherits, a value that follows fire-and-forget work after the request has ended, and a process-wide hook any library can overwrite. It also hides the dependency: a method that reads it does not say that it needs a principal.

This library takes the explicit road. `ICurrentPrincipal` is a scoped service, established at the entry point that started the scope — an ASP.NET Core request, a job runner, a remote command worker, a background loop — and read through constructor injection. A principal can also be serialized, so it travels with a remote call or a stored job; the format is replaceable.

## Quick Start

```csharp
using ArchPillar.Extensions.Principal;

services.AddCurrentPrincipal();
```

In ASP.NET Core, add the `ArchPillar.Extensions.Principal.AspNetCore` package and establish every request from `HttpContext.User`:

```csharp
app.UseAuthentication();
app.UseAuthorization();
app.UseCurrentPrincipal();
```

Anywhere else, create a scope and establish it yourself:

```csharp
await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(principal);
```

Then read it from anything resolved in the scope:

```csharp
public sealed class ArchiveOrderHandler(ICurrentPrincipal currentPrincipal)
{
    public bool CanArchive()
    {
        return currentPrincipal.Principal.IsInRole("orders.archive");
    }
}
```

## Features

| Feature | Description |
| --- | --- |
| [`ICurrentPrincipal`](features.md#icurrentprincipal) | The scope's acting principal, read through constructor injection. |
| [Establishing a scope](features.md#establishing-a-scope) | One verb, called once per scope; the scope stores the principal. To act as someone else, start a new scope. |
| [Scopes and nesting](features.md#scopes-and-nesting) | Everything in one scope shares the principal; other scopes never see it. |
| [Fail-fast rules](features.md#fail-fast-rules) | Reading an unestablished scope, or establishing twice, throws. |
| [Serialization](features.md#serialization) | `IPrincipalSerializer`, with `JsonPrincipalSerializer` as the default. |
| [Custom serializers](features.md#custom-serializers) | Store an id, load the principal from your database; resolved from the scope. |
| [ASP.NET Core add-on](features.md#aspnet-core-add-on) | `UseCurrentPrincipal()` establishes every request from `HttpContext.User`. |

## Documentation

- **[Getting Started](getting-started.md)** — install, register, establish a scope, read the principal, carry it across a boundary.
- **[Features](features.md)** — every feature, with an example each.
- **[Recommendations](recommendations.md)** — where to establish, parallel work, jobs, and what not to put in a principal.
- **[Specification](internals/SPEC.md)** — the design contract: goals, rules, the serialized format, and why the principal is not ambient.
