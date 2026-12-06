# ArchPillar.Extensions.Principal.AspNetCore

ASP.NET Core add-on for [ArchPillar.Extensions.Principal](https://github.com/ArchPillar/extensions/tree/main/docs/principal): establishes every request scope's `ICurrentPrincipal` from `HttpContext.User`.

## Why?

`ArchPillar.Extensions.Principal` gives code below the endpoint a scoped `ICurrentPrincipal`, so it never needs `HttpContext` or `IHttpContextAccessor`. Something has to establish it for each request; this middleware does, storing `HttpContext.User` as authentication and authorization left it. Nothing keeps a reference to the `HttpContext`, so a principal read late can never belong to another request.

## Quick Start

```csharp
builder.Services.AddCurrentPrincipal();

WebApplication app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseCurrentPrincipal();
```

Call it after `UseAuthentication()` and `UseAuthorization()`, so the stored user is the final one. `UseCurrentPrincipal()` throws at startup if `AddCurrentPrincipal()` was not called.

## Documentation

Full documentation — getting started, every feature, production recommendations, and the design spec — lives in the GitHub repo under [docs/principal/](https://github.com/ArchPillar/extensions/tree/main/docs/principal).

## License

MIT — see the bundled `LICENSE` file.
