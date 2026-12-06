# Getting started with ArchPillar.Extensions.Principal

## 1. Install

```bash
dotnet add package ArchPillar.Extensions.Principal
```

For ASP.NET Core, add the add-on as well:

```bash
dotnet add package ArchPillar.Extensions.Principal.AspNetCore
```

## 2. Register

```csharp
using ArchPillar.Extensions.Principal;

builder.Services.AddCurrentPrincipal();
```

This registers the scoped `ICurrentPrincipal` and the default `JsonPrincipalSerializer`.

## 3. Establish the principal where work starts

**In ASP.NET Core**, one middleware establishes every request scope from `HttpContext.User`:

```csharp
WebApplication app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseCurrentPrincipal();
```

**Anywhere else** — a background service, a message consumer, a test — create a scope and establish it before you resolve anything from it:

```csharp
public sealed class NightlyReport(IServiceScopeFactory scopeFactory) : BackgroundService
{
    private static readonly ClaimsPrincipal _system = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "nightly-report")], "System"));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(_system);

        ReportGenerator generator = scope.ServiceProvider.GetRequiredService<ReportGenerator>();
        await generator.RunAsync(stoppingToken);
    }
}
```

## 4. Read it

Take `ICurrentPrincipal` as a constructor dependency:

```csharp
public sealed class ReportGenerator(ICurrentPrincipal currentPrincipal, ILogger<ReportGenerator> logger)
{
    public Task RunAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Generating the report for {Principal}", currentPrincipal.Principal.Identity?.Name);
        return Task.CompletedTask;
    }
}
```

Reading a principal that nobody established throws an `InvalidOperationException` that names the fix — it is never silently anonymous.

## 5. Carry it across a boundary

To hand the principal to another process, or store it with queued work, serialize it, and on the other side deserialize it and establish the result:

```csharp
IPrincipalSerializer serializer = services.GetRequiredService<IPrincipalSerializer>();
var serialized = await serializer.SerializeAsync(currentPrincipal.Principal, cancellationToken);

// ... later, or elsewhere:
await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
IPrincipalSerializer receiving = scope.ServiceProvider.GetRequiredService<IPrincipalSerializer>();
ClaimsPrincipal principal = await receiving.DeserializeAsync(serialized, cancellationToken);
scope.ServiceProvider.GetRequiredService<ICurrentPrincipal>().Establish(principal);
```

The default serializer writes the claims as JSON. To store only a user id instead, see [Custom serializers](features.md#custom-serializers).
