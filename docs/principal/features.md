# Features

Every feature of `ArchPillar.Extensions.Principal` and its ASP.NET Core add-on, with an example each.

## `ICurrentPrincipal`

The acting principal of the current scope: a person, a service account, or the system.

```csharp
public interface ICurrentPrincipal
{
    ClaimsPrincipal Principal { get; }
}
```

It is a `System.Security.Claims.ClaimsPrincipal` — the type ASP.NET Core already produces and every claims-aware API accepts. An anonymous caller is a principal whose identities are unauthenticated, exactly what ASP.NET Core puts in `HttpContext.User` for an anonymous request. That is a valid, established principal; *not established* is a different thing, and reading it throws.

Take it as a constructor dependency:

```csharp
public sealed class CancelOrderHandler(ICurrentPrincipal currentPrincipal, OrdersDbContext db)
{
    public async Task CancelAsync(Guid orderId, CancellationToken cancellationToken)
    {
        Order order = await db.Orders.SingleAsync(order => order.Id == orderId, cancellationToken);
        order.Cancel(cancelledBy: currentPrincipal.Principal.FindFirst("sub")?.Value);
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

## Establishing a scope

The code that starts a scope establishes its principal, once, with `ICurrentPrincipal.Establish`. The scope stores the principal itself:

```csharp
await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(principal);
```

A principal that arrived serialized is deserialized first, with the serializer resolved from the new scope:

```csharp
IPrincipalSerializer serializer = scope.ServiceProvider.GetRequiredService<IPrincipalSerializer>();
ClaimsPrincipal principal = await serializer.DeserializeAsync(serialized, cancellationToken);
scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(principal);
```

Creating the scope stays your job, so there is one way to establish a principal and no second "create a scope with a principal" path.

A scope acts for one principal from start to end. To act as someone else — impersonation, or the system doing one step on a user's behalf — start a new scope and establish it there. Code that only reads never calls `Establish`: its scope is already established, so the call would throw.

## Scopes and nesting

Everything resolved from one scope shares its principal. A command dispatched from inside another command's handler runs in the same scope, so it acts for the same principal without any extra code.

Other scopes never see it — there is no ambient fallback. Work that runs in a **new** scope, such as a parallel fan-out where each branch needs its own `DbContext`, establishes that scope explicitly:

```csharp
await Parallel.ForEachAsync(orderIds, cancellationToken, async (orderId, token) =>
{
    await using AsyncServiceScope branch = scopeFactory.CreateAsyncScope();
    branch.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(currentPrincipal.Principal);

    await branch.ServiceProvider.GetRequiredService<OrderArchiver>().ArchiveAsync(orderId, token);
});
```

## Fail-fast rules

| Situation | Outcome |
| --- | --- |
| Reading a principal nobody established | `InvalidOperationException` naming the fixes. |
| Establishing twice in one scope | `InvalidOperationException`, saying to start a new scope instead. |
| Resolving `ICurrentPrincipal` from the root provider | `InvalidOperationException` from the container's scope validation, on by default in Development. |
| Resolving `ICurrentPrincipal` without `AddCurrentPrincipal()` | The container's `InvalidOperationException` for an unregistered service. |
| A `null` principal | `ArgumentNullException`. |
| Reading after the scope was disposed | `ObjectDisposedException`, so a captured `ICurrentPrincipal` cannot outlive its scope. |
| Deserializing a string that is not a serialized principal | `FormatException` — never an anonymous principal. |

## Serialization

`IPrincipalSerializer` turns a principal into a string and back, asynchronously in both directions:

```csharp
public interface IPrincipalSerializer
{
    ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default);
}
```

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

Members equal to their default are left out, and reading ignores unknown members, so a newer writer and an older reader interoperate. `identities`, `claims`, and each claim's `type` and `value` are required: JSON in any other shape is a `FormatException`, never an empty principal. Only identities and their claims are written: an identity's `Label`, `Actor` and `BootstrapContext` (which can hold the raw token), and a claim's `Properties`, are not.

## Custom serializers

Register your own with `AddCurrentPrincipal<TSerializer>()`. It replaces the default whichever order the calls run in and is registered as scoped. Resolve it from the scope you are establishing, and it can depend on a scoped `DbContext`:

```csharp
public sealed class UserIdPrincipalSerializer(UsersDbContext db) : IPrincipalSerializer
{
    public ValueTask<string> SerializeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(principal.FindFirst("sub")?.Value
            ?? throw new InvalidOperationException("The principal has no 'sub' claim."));
    }

    public async ValueTask<ClaimsPrincipal> DeserializeAsync(string serializedPrincipal, CancellationToken cancellationToken = default)
    {
        User user = await db.Users.SingleAsync(user => user.Id == serializedPrincipal, cancellationToken);
        return user.ToClaimsPrincipal();
    }
}

builder.Services.AddCurrentPrincipal<UserIdPrincipalSerializer>();
```

Loading on every deserialization also means the restored principal reflects the user's current roles, not the roles they had when it was serialized.

## ASP.NET Core add-on

`ArchPillar.Extensions.Principal.AspNetCore` adds one middleware:

```csharp
builder.Services.AddCurrentPrincipal();

WebApplication app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseCurrentPrincipal();
```

It establishes each request scope with `HttpContext.User` as the middleware sees it, and stores that principal — nothing keeps a reference to the `HttpContext`, so a late read can never observe another request, and a read after the request ended throws `ObjectDisposedException`. Call it **after** `UseAuthentication()` and `UseAuthorization()`: authorization replaces `HttpContext.User` when an endpoint names its own authentication scheme, and the stored principal has to be the final one. `UseCurrentPrincipal()` throws at startup if `AddCurrentPrincipal()` was not called.

A request is established once. When `UseExceptionHandler` or `UseStatusCodePagesWithReExecute` runs the pipeline again for the same request, the middleware leaves the existing principal in place.
