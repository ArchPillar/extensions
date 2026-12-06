# Features Guide

## Mapping Styles

Two styles are available and can be freely combined. Destination types must have a public parameterless constructor — constructor-based mapping is not supported.

### Member-init expression

Pass a lambda with an object initializer to `CreateMapper`. Every property assigned in the initializer is automatically tracked as a required mapping.

```csharp
OrderLine = CreateMapper<OrderLine, OrderLineDto>(src => new OrderLineDto
{
    ProductName = src.ProductName,
    Quantity    = src.Quantity,
    UnitPrice   = src.UnitPrice,
});
```

### Fluent property-by-property

Chain `.Map()` calls on the builder. Each call maps a single destination property from a source expression.

```csharp
OrderLine = CreateMapper<OrderLine, OrderLineDto>()
    .Map(d => d.ProductName, s => s.ProductName)
    .Map(d => d.Quantity,    s => s.Quantity)
    .Map(d => d.UnitPrice,   s => s.UnitPrice);
```

### Combining both

Use a member-init expression for straightforward properties, then chain `.Map()`, `.Optional()`, or `.Ignore()` for the rest:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Id       = src.Id,
    PlacedAt = src.CreatedAt,
    Lines    = src.Lines.Project(OrderLine).ToList(),
})
.Map(d => d.Status, s => s.Status.ToString())
.Optional(d => d.CustomerName, s => s.Customer.Name);
```

## Nested Mappers

Nested mapper expressions are inlined at build time — the LINQ provider sees a single flat expression tree with no delegate calls.

### Single object

Call `Map(src.X)` on the nested mapper property. The expression visitor detects this and inlines the nested mapper's body.

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Customer = CustomerMapper.Map(src.Customer),
});
```

If `src.Customer` is `null`, the result is `null` — a null guard is emitted automatically for reference types. In memory, a `null` result never lands in a destination property declared non-nullable, and [`NullHandling.Strict`](#null-handling) also fails when `src.Customer` is declared non-nullable.

### Collections

Use the `.Project(mapper)` extension followed by a collection materializer (`.ToList()`, `.ToArray()`, `.ToHashSet()`):

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Lines = src.Lines.Project(OrderLine).ToList(),
    Tags  = src.Tags.Project(TagMapper).ToHashSet(),
});
```

If the source collection is `null` during in-memory mapping, the destination gets an empty collection when it is declared non-nullable, and `null` when it is declared nullable. That matches EF Core, which never materialises a `null` collection navigation. [`NullHandling.Strict`](#null-handling) turns a `null` the annotations rule out into an error instead. In EF Core projection no guard is emitted: collection navigations are never `null` in the database.

### Dictionaries

Use standard `ToDictionary` with an inline `Map()` call in the value selector:

```csharp
Catalog = CreateMapper<Catalog, CatalogDto>(src => new CatalogDto
{
    Items = src.Items.ToDictionary(i => i.Key, i => ItemMapper.Map(i)),
});
```

### Conditional / ternary

Multiple mapper calls in a single expression are supported:

```csharp
Flex = CreateMapper<FlexSource, FlexDest>(s => new FlexDest
{
    Part = s.UseFirst ? PartMapper.Map(s.First) : PartMapper.Map(s.Second),
});
```

### Inline initializers

Nested `new { ... }` initializers within a parent mapper expression are supported. Mapper calls inside them are inlined correctly:

```csharp
Shipment = CreateMapper<ShipmentSource, ShipmentDest>(s => new ShipmentDest
{
    Id   = s.Id,
    Pack = new PackDest
    {
        Primary   = PartMapper.Map(s.Pack.Primary),
        Secondary = PartMapper.Map(s.Pack.Secondary),
    },
});
```

## Optional Properties

Properties declared with `.Optional()` are excluded from the default mapping and must be explicitly requested.

### Declaring

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Id     = src.Id,
    Status = src.Status.ToString(),
    Lines  = src.Lines.Project(OrderLine).ToList(),
})
.Optional(d => d.CustomerName, s => s.Customer.Name);
```

### Requesting — typed lambda

```csharp
var results = await dbContext.Orders
    .Project(mappers.Order, o => o
        .Include(m => m.CustomerName))
    .ToListAsync();
```

### Requesting — string path

Useful when include sets come from API parameters or external input:

```csharp
.Project(mappers.Order, o => o
    .Include("CustomerName")
    .Include("Lines.SupplierName"))
```

String paths are validated at call time — unknown paths throw `InvalidOperationException`.

### Nested includes

For optional properties on types inside collections, chain includes like EF Core's `ThenInclude`:

```csharp
.Project(mappers.Order, o => o
    .Include(m => m.Lines, line => line
        .Include(l => l.SupplierName)
        .Include(l => l.Product, product => product
            .Include(p => p.CategoryDescription))))
```

Both typed and string forms can be mixed freely.

### In-memory mapping

For in-memory `Map()` calls, all properties (required and optional) are always included — there is no need to call `Include`. This matches the expectation that in-memory mapping produces a complete object.

## Runtime Variables

Variables are typed, named properties on the context that act as placeholders in expressions. They are substituted with actual values at call time.

### Declaring

```csharp
public class AppMappers : MapperContext
{
    public Variable<int> CurrentUserId { get; } = CreateVariable<int>();

    public Mapper<Order, OrderDto> Order { get; }

    public AppMappers()
    {
        Order = CreateMapper<Order, OrderDto>(src => new OrderDto
        {
            Id      = src.Id,
            IsOwner = src.OwnerId == CurrentUserId, // Variable reference
        });
    }
}
```

### Binding at call time

```csharp
// In-memory
OrderDto dto = mappers.Order.Map(order, o => o.Set(mappers.CurrentUserId, userId));

// EF Core projection
var results = await dbContext.Orders
    .Project(mappers.Order, o => o.Set(mappers.CurrentUserId, currentUser.Id))
    .ToListAsync();
```

Variables not bound at the call site resolve to `default(T)` (`0` for `int`, `null` for reference types).

Because `CurrentUserId` is a C# property, Go to Definition navigates to its declaration, and Find All References shows every place it is used or set.

### Default values

Variables can have a default value other than `default(T)`:

```csharp
public Variable<string> Locale { get; } = CreateVariable<string>(defaultValue: "en");
```

## Enum Mapping

Enum-to-enum mappings are defined as plain C# methods. The library generates a LINQ-translatable conditional expression by calling the method for every source value and recording the result.

### Declaring

```csharp
public class AppMappers : MapperContext
{
    public EnumMapper<OrderStatus, OrderStatusDto> OrderStatusMapper { get; }

    public AppMappers()
    {
        OrderStatusMapper = CreateEnumMapper<OrderStatus, OrderStatusDto>(s => s switch
        {
            OrderStatus.Pending   => OrderStatusDto.Pending,
            OrderStatus.Shipped   => OrderStatusDto.Shipped,
            OrderStatus.Cancelled => OrderStatusDto.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(s)),
        });
    }
}
```

### Standalone use

```csharp
OrderStatusDto mapped = mappers.OrderStatusMapper.Map(OrderStatus.Pending);
```

### Inline in a parent mapper

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Status = OrderStatusMapper.Map(src.Status),
});
```

The generated expression is a chain of conditionals that EF Core can translate to SQL — no `throw` expressions, no delegate calls.

### Nullable enums

`EnumMapper` supports nullable source values with proper null propagation:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    // Nullable → nullable: null in → null out
    Status = OrderStatusMapper.Map(src.NullableStatus),

    // Nullable → non-nullable with default: null in → default value out
    Priority = PriorityMapper.Map(src.NullablePriority, PriorityDto.Normal),

    // Non-nullable → nullable: uses C#'s implicit conversion (no special handling)
    Category = CategoryMapper.Map(src.Category),
});
```

| Call | Return | Behaviour |
|------|--------|-----------|
| `Map(TSource)` | `TDest` | Non-nullable to non-nullable |
| `Map(TSource?)` | `TDest?` | Null in → null out |
| `Map(TSource?, TDest default)` | `TDest` | Null in → default value out |

All three overloads work standalone, inlined in parent mapper expressions, and in LINQ projection (EF Core translatable).

For standalone use, the nullable expression tree is available via `ToNullableExpression()`:

```csharp
Expression<Func<OrderStatus?, OrderStatusDto?>> expr = mappers.OrderStatusMapper.ToNullableExpression();
```

## Symmetric Enum Mapping

`SymmetricEnumMapper<TLeft, TRight>` provides bidirectional (bijective) mapping between two enum types from a single forward definition. The reverse mapping is derived automatically.

### Declaring

```csharp
public class AppMappers : MapperContext
{
    public SymmetricEnumMapper<OrderStatus, OrderStatusDto> StatusMapper { get; }

    public AppMappers()
    {
        StatusMapper = CreateSymmetricEnumMapper<OrderStatus, OrderStatusDto>(s => s switch
        {
            OrderStatus.Pending   => OrderStatusDto.Pending,
            OrderStatus.Shipped   => OrderStatusDto.Shipped,
            OrderStatus.Cancelled => OrderStatusDto.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(s)),
        });
    }
}
```

### Forward and reverse mapping

```csharp
// Forward: OrderStatus → OrderStatusDto
OrderStatusDto dto = mappers.StatusMapper.Map(OrderStatus.Pending);

// Reverse: OrderStatusDto → OrderStatus
OrderStatus domain = mappers.StatusMapper.MapReverse(OrderStatusDto.Shipped);
```

### Inline in parent mappers

```csharp
// Forward direction
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Status = StatusMapper.Map(src.Status),
});

// Reverse direction
OrderFromDto = CreateMapper<OrderDto, Order>(dto => new Order
{
    Status = StatusMapper.MapReverse(dto.Status),
});
```

### Nullable support

All the same nullable overloads as `EnumMapper` are available on both `Map()` and `MapReverse()`.

### Bijection validation

The mapper validates at build time that the mapping is truly one-to-one. If two source values map to the same destination value, an `InvalidOperationException` is thrown listing the conflict. For many-to-one mappings, use `EnumMapper<,>` instead.

### Expression access

```csharp
Expression<Func<OrderStatus, OrderStatusDto>>   forward  = mappers.StatusMapper.ToExpression();
Expression<Func<OrderStatus?, OrderStatusDto?>>  fwdNull  = mappers.StatusMapper.ToNullableExpression();
Expression<Func<OrderStatusDto, OrderStatus>>    reverse  = mappers.StatusMapper.ToReverseExpression();
Expression<Func<OrderStatusDto?, OrderStatus?>>  revNull  = mappers.StatusMapper.ToReverseNullableExpression();
```

## Clone Mapper

`CreateCloneMapper<T>()` creates a mapper that auto-wires every public settable property as an identity mapping (`dest.Prop = src.Prop`). This is useful for creating shallow copies of a model.

### Declaring

```csharp
public class AppMappers : MapperContext
{
    public Mapper<Order, Order> OrderClone { get; }

    public AppMappers()
    {
        OrderClone = CreateCloneMapper<Order>();
    }
}
```

### Customizing

Chain `.Ignore()` to exclude properties, or `.Map()` to override individual mappings:

```csharp
OrderClone = CreateCloneMapper<Order>()
    .Ignore(d => d.Id)                              // Don't copy the primary key
    .Map(d => d.Lines, s => s.Lines.ToList());      // Deep-copy the collection
```

### Behavior

- The clone is **shallow** — reference-type properties copy the reference, not the object
- All standard mapper features apply: coverage validation, `MapTo`, expression projection
- Works with both in-memory mapping and LINQ projection

## MapTo

`MapTo` assigns mapped properties onto a pre-existing destination instance rather than creating a new one.

### Use cases

- Updating an EF Core tracked entity from a command/DTO
- Patching an existing view-model in place
- Scenarios where the caller owns the destination lifetime

### Usage

```csharp
// Basic
mappers.Order.MapTo(command, existingOrder);

// With variables
mappers.Order.MapTo(command, existingOrder, o => o.Set(mappers.CurrentUserId, userId));
```

### Behavior

- All required and optional properties are assigned (same `IncludeAll` rule as in-memory `Map`)
- Nested scalar properties are **replaced** (not recursively merged)
- Collection properties follow their configured `CollectionMapToMode` (default: `Shallow`)
- If `source` is `null`, the call is a no-op
- If `destination` is `null`, `ArgumentNullException` is thrown
- Zero allocation for scalar-only mappings (no intermediate object is created)

`MapTo` is in-memory only — there is no LINQ/EF Core equivalent.

### Collection update modes

By default, `MapTo` replaces collection references (same as `Map`). For scenarios that require preserving the existing collection instance or individual elements, configure the mode on the builder:

| Mode | Behaviour |
|------|-----------|
| `Shallow` (default) | Replace the collection reference with a newly mapped collection. Identical to `Map` behaviour. |
| `Deep` | Preserve the collection instance: clear it and re-add newly mapped items. The reference on the destination is unchanged. Useful for observable collections or data-binding scenarios. |
| `DeepWithIdentity` | Preserve both the collection instance and individual element instances that match by key. Existing items are updated via `MapTo`, new source items are mapped and added, unmatched destination items are removed. Critical for EF Core change-tracked collections. |

**Deep** — preserve the collection instance:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto { ... })
    .MapToCollection<OrderLineDto>(dest => dest.Lines, CollectionMapToMode.Deep);
```

**DeepWithIdentity** — preserve both the collection and matching elements:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto { ... })
    .MapToCollection(
        dest => dest.Lines,          // destination collection
        src  => src.Lines,           // raw source collection (pre-projection)
        OrderLine,                   // nested mapper (for Map + MapTo)
        srcKey:  src  => src.Id,     // source element key
        destKey: dest => dest.Id);   // destination element key
```

With `DeepWithIdentity`, EF Core's change tracker sees individual entity state changes (`Modified`, `Added`, `Deleted`) rather than a wholesale collection replacement.

## Coverage Validation

The builder validates that every destination property is accounted for. Three modes are available:

### NonNullableProperties (default)

Every non-nullable property must be covered by `.Map()`, `.Optional()`, or `.Ignore()`. Nullable reference types and nullable value types (`int?`, `string?`) are auto-ignored.

```csharp
// This is the default — no configuration needed
OrderLine = CreateMapper<OrderLine, OrderLineDto>()
    .Map(d => d.ProductName, s => s.ProductName)
    .Map(d => d.Quantity, s => s.Quantity)
    .Map(d => d.UnitPrice, s => s.UnitPrice);
    // string? SupplierName is auto-ignored
```

### AllProperties

Every writable property must be explicitly covered, regardless of nullability:

```csharp
OrderLine = CreateMapper<OrderLine, OrderLineDto>()
    .SetCoverageValidation(CoverageValidation.AllProperties)
    .Map(d => d.ProductName, s => s.ProductName)
    .Map(d => d.Quantity, s => s.Quantity)
    .Map(d => d.UnitPrice, s => s.UnitPrice)
    .Map(d => d.SupplierName, s => s.SupplierName); // Must be explicit
```

### None

Skip validation entirely. Use with caution — unmapped non-nullable value types silently receive `default` values.

```csharp
OrderLine = CreateMapper<OrderLine, OrderLineDto>()
    .SetCoverageValidation(CoverageValidation.None)
    .Map(d => d.ProductName, s => s.ProductName);
    // No error for missing properties
```

### Context-level default

Override `DefaultCoverageValidation` on your context to change the default for all mappers:

```csharp
public class StrictMappers : MapperContext
{
    protected override CoverageValidation DefaultCoverageValidation
        => CoverageValidation.AllProperties;

    // All mappers in this context default to AllProperties
}
```

Individual mappers can still override via `.SetCoverageValidation()`.

## Null Handling

`NullHandling` decides what in-memory mapping does when a nested source, a collection, or a link in a member chain is `null`. LINQ projection is unaffected: the database propagates `null` through navigations itself and never yields a `null` collection navigation.

One rule holds in both modes: **`null` never lands in a destination property declared non-nullable** (including `string`). A collection becomes empty under `Lenient`; anything else throws an `InvalidOperationException` naming the mapper and the property, instead of writing `null`.

| `null` in memory | `Lenient` (default) | `Strict` |
|---|---|---|
| into a nullable destination | `null` | `null`, unless the `null` member is declared non-nullable: then throws |
| collection into a non-nullable destination | empty collection | throws |
| anything else into a non-nullable destination | throws | throws |
| a value read through a `null` link inside a larger expression (`src.A!.Count > 5`) | throws | throws |

`Lenient` behaves like EF Core: a missing reference is `null`, a missing collection is empty, and a nullable destination keeps `null` as the signal that the source was `null` too. `Strict` treats nullable reference type annotations as a contract, so a forgotten `Include` or a gap left by a deserialiser fails with a message naming the member, instead of silently mapping to "nothing". Members without annotations never throw under `Strict`. Under `Strict`, `MapTo` collection modes throw the same way; under `Lenient` they clear the destination collection.

### Null-safe member chains

C# does not allow `?.` inside an expression tree (CS8072), so a mapper reads an optional path with `!`:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    CustomerName = src.Customer!.Name,              // string?
    City         = src.Customer.Address!.City,      // string?
    Visits       = src.Customer.Visits,             // int?
});
```

The `!` only silences the compiler. In memory, the chain behaves like `?.`: a `null` link short-circuits the rest of the chain, and the nullable destinations above receive `null`. A value read through a `null` link (`int Visits`, or `src.Customer!.Visits > 5`) has nothing to give, so it throws instead of a bare `NullReferenceException`. In a LINQ projection the database does the same propagation through the joined navigations.

Set the mode globally, per context, or per mapper:

```csharp
var options = new GlobalMapperOptions().SetNullHandling(NullHandling.Strict);

public class AppMappers : MapperContext
{
    protected override NullHandling DefaultNullHandling => NullHandling.Strict;
}

Order = CreateMapper<Order, OrderDto>(src => new OrderDto { /* … */ })
    .SetNullHandling(NullHandling.Strict);
```

Each mapper applies its own mode, including when it is inlined into a parent.

## Mapper Inheritance

When mapping to a destination type hierarchy, use `Inherit()` to reuse the base mapper's property mappings instead of duplicating them.

### Declaring a base mapper

```csharp
public class DocumentMappers : MapperContext
{
    public Mapper<Document, DocumentSummaryDto> Summary { get; }
    public Mapper<Document, DocumentDetailDto> Detail { get; }
    public Mapper<Document, DocumentStatsDto> Stats { get; }

    public DocumentMappers()
    {
        Summary = CreateMapper<Document, DocumentSummaryDto>(src => new DocumentSummaryDto
        {
            Id     = src.Id,
            Title  = src.Title,
            Author = src.Author,
        })
        .Optional(dest => dest.Category, src => src.Category);

        Detail = Inherit(Summary).For<DocumentDetailDto>()
            .Map(dest => dest.Content,   src => src.Content)
            .Map(dest => dest.CreatedAt, src => src.CreatedAt)
            .Optional(dest => dest.ReviewerName, src => src.ReviewedBy.Name);

        Stats = Inherit(Summary).For<DocumentStatsDto>()
            .Map(dest => dest.ViewCount, src => src.ViewCount);
    }
}
```

`Detail` and `Stats` automatically inherit the `Id`, `Title`, `Author`, and `Category` mappings from `Summary`. Only the new properties need to be mapped.

### Derived source types

When both source and destination types are derived, use the two-type-parameter overload:

```csharp
TechnicalDetail = Inherit(Summary).For<TechnicalDocument, TechnicalDocumentDto>()
    .Map(dest => dest.Content,   src => src.Content)
    .Map(dest => dest.CreatedAt, src => src.CreatedAt)
    .Map(dest => dest.Language,  src => src.Language);
```

### Behavior

- All property mappings (required, optional, ignored) are inherited
- Coverage validation runs against the full derived destination type
- Optional properties propagate correctly — inherited optionals remain optional
- `MapTo` works identically on inherited mappers
- Nested mapper inlining and expression transformers work as expected

## Expression Transformers

Expression transformers rewrite mapper expression trees during compilation. This is useful for replacing patterns that EF Core cannot translate (e.g., custom implicit conversions, method calls) with translatable equivalents.

### Implementing a transformer

```csharp
public class MethodCallTransformer : ExpressionVisitor, IExpressionTransformer
{
    public Expression Transform(Expression expression) => Visit(expression);

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        // Replace untranslatable method calls with EF Core-safe equivalents
        return base.VisitMethodCall(node);
    }
}
```

### Registration levels

Transformers run in order: **global → per-context → per-mapper**.

```csharp
// Global — applies to all contexts (register via DI)
var globalOptions = new GlobalMapperOptions();
globalOptions.AddTransformer(new CastTransformer());
services.AddSingleton(globalOptions);

// Per-context — applies to all mappers in this context
public class AppMappers : MapperContext
{
    public AppMappers(GlobalMapperOptions globalOptions) : base(globalOptions)
    {
        AddTransformer(new MyContextTransformer());
    }
}

// Per-mapper — applies to a single mapper
Order = CreateMapper<Order, OrderDto>(...)
    .WithTransformers(new MyMapperTransformer());
```

Alternatively, use the standard `IOptions<T>` pattern. The library itself has no
dependency on `Microsoft.Extensions.Options`, but your `MapperContext` subclass
can accept `IOptions<GlobalMapperOptions>` and unwrap it:

```csharp
services.Configure<GlobalMapperOptions>(o =>
    o.AddTransformer(new CastTransformer()));
services.AddSingleton<AppMappers>();

public class AppMappers : MapperContext
{
    public AppMappers(IOptions<GlobalMapperOptions> options) : base(options.Value)
    {
        AddTransformer(new MyContextTransformer());
    }
}
```

### Built-in base classes

The library provides two abstract base classes for common transformation patterns:

**`MethodCallTransformer`** — replaces calls to a specific method with a custom expression:

```csharp
public sealed class IsPositiveTransformer : MethodCallTransformer
{
    protected override MethodInfo Method { get; }
        = typeof(Money).GetMethod(nameof(Money.IsPositive))!;

    protected override Expression Replacement(
        Expression? instance, IReadOnlyList<Expression> arguments)
        => Expression.GreaterThan(
            Expression.Property(instance!, nameof(Money.Amount)),
            Expression.Constant(0m));
}
```

`MethodCallTransformer` automatically handles:
- Generic method instantiations (matches against the open generic definition)
- Methods inherited from generic base classes (e.g., `ValueObject<Money>`)
- Methods defined on interfaces (resolves the concrete implementation via interface mapping)

**`CastTransformer<TSource, TTarget>`** — replaces cast expressions (implicit/explicit conversions) with a custom expression:

```csharp
public sealed class MoneyToAmountTransformer : CastTransformer<Money, decimal>
{
    protected override Expression Replacement(Expression operand)
        => Expression.Property(operand, nameof(Money.Amount));
}
```

The source type match uses `IsAssignableTo`, so specifying a base class or interface matches all derived/implementing types.

### Constraints

- Transformers must return an expression of the same type as their input
- The expression body must remain a `MemberInitExpression`
- Violations throw `InvalidOperationException` with a clear message identifying the offending transformer

## Composing Contexts

Multiple `MapperContext` subclasses can be composed into a larger unit via plain constructor injection — no library support required:

```csharp
public class AppMappers
{
    public OrderMappers Orders { get; }
    public ProductMappers Products { get; }

    public AppMappers(OrderMappers orders, ProductMappers products)
    {
        Orders   = orders;
        Products = products;
    }
}
```

Register all contexts in DI:

```csharp
builder.Services.AddSingleton<OrderMappers>();
builder.Services.AddSingleton<ProductMappers>();
builder.Services.AddSingleton<AppMappers>();
```

This is a plain C# pattern — the library imposes no constraint on how contexts are organized or composed.

## EF Core Integration

The core library is provider-agnostic — `Project(mapper)` and `ToExpression()` produce plain expression trees that EF Core translates. The companion package **`ArchPillar.Extensions.Mapper.EntityFrameworkCore`** adds extra query support, enabled by a single call:

```bash
dotnet add package ArchPillar.Extensions.Mapper.EntityFrameworkCore
```

```csharp
// Program.cs
builder.Services.AddDbContext<AppDbContext>(options =>
    options
        .UseNpgsql(connectionString)
        .UseArchPillarMapper());
```

`UseArchPillarMapper` takes no arguments and returns the same builder for chaining.
Mappers are never declared up front: every mapper is resolved from the constant it
appears as in the query, and enum mapper tables are computed on demand the first time
a given mapper is used. The companion package is opt-in precisely so the core library
stays provider-agnostic and free of any EF Core dependency — add it only when you need
the two capabilities below.

> The [Mapper.WebShopSample](../../samples/Mapper/Mapper.WebShopSample/) wires
> `UseArchPillarMapper()` into an ASP.NET Core app and exercises both whole-row
> `Project(mapper)` and direct mapper calls inside hand-written queries.

### Direct mapper calls in hand-written queries

`Project(mapper)` projects a whole row. Sometimes you instead want a custom `Select` and to map only *one* property with a mapper. Without the integration, EF Core cannot translate a `Mapper.Map()` / `Project()` call sitting inside your own projection — it is a delegate call. With it, finish the query with `ApplyMappers()` and those calls are inlined into the mapper's projection expression, so the whole query is still translated server-side:

```csharp
using ArchPillar.Extensions.Mapper.EntityFrameworkCore;

var rows = await db.Orders
    .Where(o => o.IsActive)
    .Select(o => new OrderRow
    {
        OrderId       = o.Id,                                        // your own projection
        CustomerEmail = o.Customer.Email,                           // your own projection
        Status        = mappers.StatusMapper.Map(o.Status),         // an enum mapper, as a flat SQL CASE
        Order         = mappers.Order.Map(o),                       // one property via a mapper
        Lines         = o.Lines.Project(mappers.OrderLine).ToList(), // a collection via a mapper
    })
    .ApplyMappers()
    .ToListAsync();
```

Both scalar `Map()` and collection `Project()` are inlined; nested mappers, enum mappers, and variables inside them resolve exactly as they do for a top-level `Project(mapper)`.

### Why `ApplyMappers()` — and what happens without it

`ApplyMappers()` runs at query-construction time, *before* EF Core's parameter extraction. Prefer it on every query that mixes your own projection with mapper calls.

Without it, an automatic interceptor runs the same rewrite at query-compilation time, *after* parameter extraction. That works for the simple case, but it cannot handle two others, and both fail with an error pointing to `ApplyMappers()`:

- **A mapper captured in a closure** — a local variable or a method parameter, which is how a minimal API handler receives injected services. EF Core has already turned the closure into a query parameter, so the mapper can no longer be read. A mapper reached through a field or a primary constructor parameter is not affected.
- **A mapper that contains an `Invoke` call** — a nested mapping deliberately opted out of expression-tree inlining.

A mapper reached through a field also has a cost without `ApplyMappers()`: the object holding that field becomes part of EF Core's query cache key, so a handler created per request recompiles its query on every request.

Whole-row `.Project(mapper)` already runs at construction time, so it never needs the explicit call.

### Requesting optional properties at the call site

The plain `Map(src)` / `Project(mapper)` overloads project the required properties only. To pull in optional properties, use the options overloads from the `ArchPillar.Extensions.Mapper.EntityFrameworkCore` namespace:

```csharp
using ArchPillar.Extensions.Mapper.EntityFrameworkCore;

db.Orders.Select(o => mappers.Order.Map(o, c => c.Include(m => m.CustomerName)));

db.Orders.Select(o => new OrderRow
{
    OrderId = o.Id,
    Lines   = o.Lines.Project(mappers.OrderLine, c => c.Include(m => m.SupplierName)).ToList(),
});
```

### Enum mappers → flat SQL CASE

`EnumMapper.Map()` and `SymmetricEnumMapper.Map()` / `.MapReverse()` calls used directly in a query are translated to a flat SQL `CASE … WHEN … END` with one branch per enum value, instead of the nested conditional chain the provider-agnostic path emits. This keeps SQL nesting shallow (important for providers with nesting limits) for enums with many values:

```csharp
db.Orders.Select(o => mappers.OrderStatusMapper.Map(o.Status)); // → CASE o.Status WHEN 0 THEN … END
```

### Notes

- The integration resolves mappers through the `context.Mapper` access pattern (the same way registered contexts are scanned). Mappers reached only through a non-`MapperContext` facade are not recognized.
- Variable values bound at an inline call site bake in as constants captured at compile time; prefer `Include()` for optional properties.
- `Map()` / `Project()` used inside a **mapper definition** are always inlined by the core library and do not need this package — it is only for direct calls inside your own queries.
