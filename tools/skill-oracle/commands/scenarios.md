# Scenarios for the archpillar-commands skill oracle

Give a fresh agent this file (and, for the skill arm only, a copy of `SKILL.md`) in an empty folder
outside the repository. It writes one C# file per scenario. The types below under `Oracle.Fakes` are
provided by the harness; the agent must not define them.

```csharp
namespace Oracle.Fakes;

public interface IOrderStore
{
    Guid Create(string customerId, int quantity);
    bool Exists(Guid orderId);
    bool Cancel(Guid orderId); // false when no order has that id
}

public interface IUnitOfWork
{
    Task BeginAsync(CancellationToken cancellationToken);
    Task CommitAsync(CancellationToken cancellationToken);
    Task RollbackAsync(CancellationToken cancellationToken);
}

public sealed record Product(string Sku, string Name);

public interface IProductStore
{
    void AddRange(IReadOnlyList<Product> products);
}
```

The app uses the ArchPillar.Extensions.Commands package (and Microsoft.Extensions.DependencyInjection).

## 1. Orders.cs — namespace `Oracle.Orders`

Write the command side of an order service:
- `CreateOrder(string CustomerId, int Quantity)` creates an order through `IOrderStore` and returns
  the new order's `Guid`. `CustomerId` is required; `Quantity` must be between 1 and 100. Invalid
  input must come back to the caller as a validation failure listing each invalid field, not as an
  exception.
- `CancelOrder(Guid OrderId)` cancels through `IOrderStore`; an unknown order is reported as not
  found.
- `public static class OrdersModule` with `public static IServiceCollection AddOrders(IServiceCollection services)`
  registering everything these commands need (the host registers `IOrderStore`, logging and metrics).

## 2. UnitOfWork.cs — namespace `Oracle.UnitOfWork`

Every command dispatched in the app must run inside a unit of work: begin before the command is
validated and handled, commit when the dispatch succeeded, roll back when it failed, whether the
handler returned a failure or threw. The caller still gets the dispatch's own result.
- Write the cross-cutting piece, named `UnitOfWorkMiddleware`, using `IUnitOfWork`.
- `public static class UnitOfWorkModule` with `public static IServiceCollection AddUnitOfWork(IServiceCollection services)`
  registering it (the host registers `IUnitOfWork` and the command handlers).

## 3. Import.cs — namespace `Oracle.Import`

Products are imported in bulk:
- `ImportProduct(string Sku, string Name)` is one product to import; both values are required.
- A list of them is dispatched in one call. Store them through `IProductStore.AddRange` in a single
  call for the whole list, not one call per product. If any item is invalid, the whole import is
  rejected as a validation failure and nothing is stored.
- `public static class ImportModule` with `public static IServiceCollection AddImport(IServiceCollection services)`
  registering everything (the host registers `IProductStore`).
