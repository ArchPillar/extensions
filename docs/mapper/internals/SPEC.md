# Mapper Library Specification

## Overview

A .NET C# library for object-to-object DTO mapping and LINQ/EF Core expression projection. Designed around **simplicity, transparency, and traceability** — a deliberate departure from convention-over-configuration approaches like AutoMapper.

The core philosophy: mappers are explicit, named, visible, and traceable. There is no magic. Every mapped property is declared. IDE navigation (Go to Definition, Find All References) works on mapper code the same as any other code.

---

## Goals

- **Traceability**: every mapper and variable is a named property on a concrete class; usages can be found via standard IDE tooling
- **Simplicity**: minimal API surface, no attribute soup, no global static state
- **Type safety**: mapping mismatches should be caught at compile time where possible
- **Dual mode**: the same mapper definition drives both in-memory object mapping and LINQ expression projection
- **Reuse / composability**: nested model mappers are automatically reused without re-declaration
- **Optional properties**: properties can be opt-in (like EF Core `.Include()`), only applied when explicitly requested
- **Runtime variables**: expression slots that can be filled with a value or `null` at invocation time, discoverable as typed C# properties
- **Performance**: expression compilation is cached; object mapping uses compiled delegates

---

## Non-Goals

- No convention-based auto-discovery of properties
- No global mapper registry
- No reflection-based mapping at runtime (except for initial compilation)
- No XML/attribute configuration

---

## Design Pattern: Mapper Context

Mappers are grouped into a **Mapper Context** class, modeled after how `DbContext` works in EF Core.

```csharp
public class AppMappers : MapperContext
{
    // Variables are real C# properties — discoverable, navigable, referenceable
    public Variable<int> CurrentUserId { get; } = CreateVariable<int>();

    public Mapper<OrderLine, OrderLineDto> OrderLine { get; }
    public Mapper<Order, OrderDto> Order { get; }

    public AppMappers()
    {
        // Property-by-property style
        OrderLine = CreateMapper<OrderLine, OrderLineDto>()
            .Map(dest => dest.ProductName, src => src.Product.Name)
            .Map(dest => dest.Quantity,    src => src.Quantity)
            .Map(dest => dest.UnitPrice,   src => src.UnitPrice);

        // Member-init expression passed directly to CreateMapper (optional)
        Order = CreateMapper<Order, OrderDto>(src => new OrderDto
            {
                Id       = src.Id,
                PlacedAt = src.CreatedAt,
                Lines    = OrderLine.Map(src.Lines),   // nested mapper reuse
                IsOwner  = src.OwnerId == CurrentUserId,
            })
            .Optional(dest => dest.CustomerName, src => src.Customer.Name); // opt-in
    }
}
```

---

## Core Concepts

### 1. MapperContext

Abstract base class that hosts mapper and variable properties.

- Users subclass `MapperContext`
- Mapper and variable properties are initialized in the constructor
- Provides `CreateMapper<TSource, TDest>()` and `CreateVariable<T>(name?, defaultValue?)` factory methods

**Logical grouping via nesting**: `MapperContext` subclasses can be composed into larger contexts via constructor injection — no library support required. This is a plain C# pattern:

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

The library imposes no constraint here — this is left entirely to the developer and their DI container.

#### Composable MapperContexts via Dependency Injection

In larger applications, a single `MapperContext` containing every mapper becomes unwieldy. Split mappings into multiple focused `MapperContext` subclasses and wire them together via constructor injection — exactly the same pattern used for any other service in a DI container.

**Step 1 — Leaf context (no dependencies):**

```csharp
public class PublisherMappers : MapperContext
{
    public Mapper<Publisher, PublisherDto> Publisher { get; }

    public PublisherMappers()
    {
        Publisher = CreateMapper<Publisher, PublisherDto>(src => new PublisherDto
        {
            Id   = src.Id,
            Name = src.Name,
        })
        .Optional(dest => dest.Country, src => src.Country);
    }
}
```

**Step 2 — Dependent context (receives leaf via constructor):**

```csharp
public class BookMappers : MapperContext
{
    public Mapper<Book, BookDto> Book { get; }

    public BookMappers(PublisherMappers publisherMappers)
    {
        Book = CreateMapper<Book, BookDto>(src => new BookDto
        {
            Id        = src.Id,
            Title     = src.Title,
            Price     = src.Price,
            Publisher = publisherMappers.Publisher.Map(src.Publisher),
        });
    }
}
```

The nested `publisherMappers.Publisher.Map(src.Publisher)` call works exactly like a mapper reference within the same context — the expression visitor inlines the nested expression tree at build time.

**Step 3 — Deeper chain (three levels):**

```csharp
public class AuthorMappers : MapperContext
{
    public Mapper<Author, AuthorDto> Author { get; }

    public AuthorMappers(BookMappers bookMappers)
    {
        Author = CreateMapper<Author, AuthorDto>(src => new AuthorDto
        {
            Id   = src.Id,
            Name = src.Name,
        })
        .Optional(dest => dest.Books, src => src.Books.Project(bookMappers.Book).ToList());
    }
}
```

**Step 4 — Optional composite facade:**

```csharp
public class CompositeMappers(
    PublisherMappers publishers,
    BookMappers books,
    AuthorMappers authors)
{
    public PublisherMappers Publishers { get; } = publishers;
    public BookMappers Books { get; } = books;
    public AuthorMappers Authors { get; } = authors;
}
```

**DI registration (e.g., ASP.NET Core):**

```csharp
services.AddSingleton<PublisherMappers>();
services.AddSingleton<BookMappers>();
services.AddSingleton<AuthorMappers>();
services.AddSingleton<CompositeMappers>();
```

**Key behaviours:**

- Nested mapper inlining works identically across context boundaries — the expression visitor sees the same `Mapper<T,T>.Map()` / `.Project()` calls regardless of which context owns the mapper.
- Optional properties on a nested mapper from another context propagate correctly via `.Include()` / `ThenInclude`-style chaining.
- Multiple contexts can safely share the same leaf context instance (singleton).
- Circular dependencies between contexts are not supported (and will cause a `StackOverflowException` or exceed the max nesting depth).

### 2. Mapper&lt;TSource, TDest&gt;

Represents a single mapping configuration. `TDest` must have a public parameterless constructor — constructor-based mapping is not supported because EF Core cannot translate parameterized constructor calls in expression trees. This is validated at build time when `CreateMapper` is called.

- Configured via a fluent builder
- Produces both:
  - A compiled `Func<TSource, TDest>` delegate for in-memory mapping
  - A `Expression<Func<TSource, TDest>>` for LINQ/EF Core projection

### 3. Property Mapping

Two styles are available and can be combined:

**Member-init expression** (passed to `CreateMapper` as an optional parameter):

```csharp
CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Id       = src.Id,
    PlacedAt = src.CreatedAt,
})
```

This expression is used as the base mapping. Additional `.Map()` or `.Optional()` calls extend it.

**Property-by-property** fluent style:

```csharp
CreateMapper<Order, OrderDto>()
    .Map(dest => dest.Id,       src => src.Id)
    .Map(dest => dest.PlacedAt, src => src.CreatedAt)
```

Both styles can be mixed: use a member-init expression for simple properties, then chain `.Optional()` for opt-in ones.

### 4. Nested Mapper Reuse

The expression visitor detects two call patterns and inlines the nested mapper's expression tree at build time:

**Single nested object** — call `Map(src.X)` (the expression-safe, no-options overload):

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Customer = CustomerMapper.Map(src.Customer),
})
```

**Nested collections** — use the `IEnumerable<T>.Project(mapper)` extension. The caller controls the target collection type:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Lines = src.Lines.Project(OrderLine).ToList(),
    Tags  = src.Tags.Project(TagMapper).ToHashSet(),
})
```

**Dictionaries** — use `Map(src.X)` inside standard LINQ `ToDictionary` lambdas:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    LookupById = src.Items.ToDictionary(i => i.Id, i => ItemMapper.Map(i)),
})
```

In all cases the visitor inlines the nested mapper's full `MemberInitExpression` — the LINQ provider sees no delegate calls, only a plain expression tree, ensuring full server-side translation in EF Core (no N+1, no client-side evaluation). `OrderLine`, `TagMapper`, `ItemMapper` are all real C# property references, fully navigable by IDE tooling.

#### Opting out of inlining — `Invoke`

Inlining requires the nested mapper to be translatable to SQL. When a nested mapping cannot (or should not) be translated — for example it routes through a custom instance method, or relies on logic the LINQ provider rejects — call `Invoke(src.X)` instead of `Map(src.X)`:

```csharp
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Form = FormMapper.Invoke(src.Form),   // NOT inlined; the mapper is invoked on the materialised source
})
```

Where `Map(src.X)` is folded into the query and never actually called, `Invoke(src.X)` is rewritten — during `ToExpression()` — into a call to the mapper's already-compiled delegate, held in a small non-mapper `MapperInvokeBox`. The provider materialises `src.Form`, lifts the box into a query parameter (its type is not a mapper, so it escapes both the entity-equality rules and the integration's mapper-pinning filter), and invokes the nested mapper in memory on the result. The mapper's expression is never re-extracted or recompiled — the box carries its cached delegate. This sidesteps EF Core's rejection of a projection that captures the `MapperContext` as a constant (the "could potentially cause a memory leak" error) that an inlined non-translatable mapper would otherwise trigger.

This works on the `Project` / `ToExpression` path **with or without** the EF Core integration (`UseArchPillarMapper`), and at any nesting depth. `Invoke` behaves identically to `Map` for in-memory object mapping. It applies to single objects; for collections, the inlined `Project` path remains the translatable option.

> **Limitation:** a *direct* `mapper.Map(o)` call typed into a hand-written query (inlined by `UseArchPillarMapper`'s interceptor) whose mapper itself contains an `Invoke` is not supported — the interceptor runs after EF's parameter extraction, so the box can no longer be lifted to a parameter. Use the `Project` / `ToExpression` path for mappers that contain `Invoke`.

### 5. Optional Properties

Properties declared as optional are excluded from the default mapping and must be explicitly requested at the call site:

```csharp
CreateMapper<Order, OrderDto>()
    .Optional(dest => dest.CustomerName, src => src.Customer.Name)
```

Requesting optional properties — including on deeply nested types and types inside collections — mirrors EF Core's `Include` / `ThenInclude` chaining. Both a typed lambda form and a dot-separated string form are supported. The string form enables optional property sets to be received from HTTP API parameters or other external sources.

```csharp
// Typed lambda — compile-time safe, IDE-navigable
query.Project(mapper.Order, o => o
    .Include(m => m.CustomerName)
    .Include(m => m.Lines, line => line.Include(l => l.SupplierName)));

// String notation — same semantics, useful when driven by external input
query.Project(mapper.Order, o => o
    .Include("CustomerName")
    .Include("Lines.SupplierName"));

// Both forms can be combined freely
query.Project(mapper.Order, o => o
    .Include(m => m.CustomerName)
    .Include("Lines.SupplierName"));

// Object mapping — variables only (MapOptions has Set but not Include)
mapper.Order.Map(order, o => o
    .Set(mapper.CurrentUserId, userId));
```

String paths are validated at call time against the mapper's declared optional properties; an unknown path throws an `InvalidOperationException` with the offending path in the message.

The options builder is aware of the nested mapper's declared optional properties and provides them in a typed, chained manner.

### 6. Runtime Variables

Variables are typed, named properties on the `MapperContext`. They act as expression placeholders that are substituted with actual values (or `null` / `default`) at call time.

```csharp
// Declared on the context — a real C# property, fully navigable
public Variable<int> CurrentUserId { get; } = CreateVariable<int>();

// Used inside a mapping expression
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    IsOwner = src.OwnerId == CurrentUserId,
})
```

At the call site, the caller references the context property — no magic strings:

```csharp
query.Project(mapper.Order, o => o.Set(mapper.CurrentUserId, userId));
```

Because `CurrentUserId` is a property, Go to Definition navigates to its declaration, and Find All References shows every place it is set or used.

Variables that are not set at the call site resolve to `default(T)` (i.e., `0` for `int`, `null` for reference types).

### 7. Enum Mapping

Enum-to-enum mappings are defined as explicit mapping methods — not as expression lambdas. The library generates the mapping expression automatically by calling the method for every possible input value and recording the output, producing a `switch`-expression tree that EF Core can translate.

```csharp
public class AppMappers : MapperContext
{
    public EnumMapper<OrderStatus, OrderStatusDto> OrderStatus { get; }

    public AppMappers()
    {
        OrderStatus = CreateEnumMapper<OrderStatus, OrderStatusDto>(MapOrderStatus);
    }

    private static OrderStatusDto MapOrderStatus(OrderStatus status) => status switch
    {
        OrderStatus.Pending   => OrderStatusDto.Pending,
        OrderStatus.Shipped   => OrderStatusDto.Shipped,
        OrderStatus.Cancelled => OrderStatusDto.Cancelled,
        _                     => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
```

The generated expression is equivalent to:

```csharp
src => src.Status == OrderStatus.Pending   ? OrderStatusDto.Pending   :
       src.Status == OrderStatus.Shipped   ? OrderStatusDto.Shipped   :
       src.Status == OrderStatus.Cancelled ? OrderStatusDto.Cancelled :
       default(OrderStatusDto)
```

The fallback uses `default(TDest)` instead of `throw` — all enum values are covered by the conditional chain, and `default` keeps the expression translatable by EF Core.

`EnumMapper<TSource, TDest>` can be used standalone or inlined into a parent mapper just like a regular `Mapper<T,T>`.

#### Nullable Enum Mapping

When source or destination enum properties are nullable (`OrderStatus?`), `EnumMapper` provides additional overloads:

| Call | Return | Behaviour |
|------|--------|-----------|
| `Map(TSource)` | `TDest` | Non-nullable to non-nullable (existing) |
| `Map(TSource?)` | `TDest?` | Null in → null out |
| `Map(TSource?, TDest default)` | `TDest` | Null in → default value out |

All three overloads work standalone, inlined in parent mapper expressions, and in LINQ projection (EF Core translatable).

**Nullable to nullable** — destination property is `TDest?`:

```csharp
Status = OrderStatusMapper.Map(src.NullableStatus),
```

**Nullable to non-nullable with default** — destination property is `TDest`:

```csharp
Status = OrderStatusMapper.Map(src.NullableStatus, OrderStatusDto.Pending),
```

**Non-nullable to nullable** — no special handling needed. Assigning `TDest` to a `TDest?` property uses C#'s implicit conversion:

```csharp
// src.Status is OrderStatus, dest.Status is OrderStatusDto?
Status = OrderStatusMapper.Map(src.Status),
```

Standalone nullable expressions are available via `ToNullableExpression()`:

```csharp
Expression<Func<OrderStatus?, OrderStatusDto?>> expr = mapper.ToNullableExpression();
```

### 8. Symmetric Enum Mapping

`SymmetricEnumMapper<TLeft, TRight>` provides bidirectional (bijective) mapping between two enum types from a single forward definition. The reverse mapping is derived automatically by inverting the computed pairs.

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

**Forward and reverse mapping:**

```csharp
// Forward: TLeft → TRight
OrderStatusDto dto = mappers.StatusMapper.Map(OrderStatus.Pending);

// Reverse: TRight → TLeft
OrderStatus domain = mappers.StatusMapper.MapReverse(OrderStatusDto.Shipped);
```

**Inline in parent mappers:**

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

**Nullable support** — all the same overloads as `EnumMapper`:

| Call | Return | Behaviour |
|------|--------|-----------|
| `Map(TLeft)` / `MapReverse(TRight)` | `TRight` / `TLeft` | Non-nullable |
| `Map(TLeft?)` / `MapReverse(TRight?)` | `TRight?` / `TLeft?` | Null in → null out |
| `Map(TLeft?, TRight default)` / `MapReverse(TRight?, TLeft default)` | `TRight` / `TLeft` | Null in → default value out |

**Expression access:**

```csharp
Expression<Func<OrderStatus, OrderStatusDto>>   forward  = mapper.ToExpression();
Expression<Func<OrderStatus?, OrderStatusDto?>>  fwdNull  = mapper.ToNullableExpression();
Expression<Func<OrderStatusDto, OrderStatus>>    reverse  = mapper.ToReverseExpression();
Expression<Func<OrderStatusDto?, OrderStatus?>>  revNull  = mapper.ToReverseNullableExpression();
```

**Inner mapper access** — `Forward` and `Reverse` properties expose the underlying `EnumMapper<,>` instances for advanced scenarios.

**Bijection validation** — at build time the mapper validates that the mapping is truly one-to-one. If two source values map to the same destination value, an `InvalidOperationException` is thrown listing the conflict. For many-to-one mappings, use `EnumMapper<,>` instead.

### 9. Clone Mapper

`CreateCloneMapper<T>()` creates a mapper that auto-wires every public settable property as an identity mapping (`dest.Prop = src.Prop`). This is useful for creating shallow copies of a model.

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

The clone is shallow — reference-type properties copy the reference, not the object. Chain `.Ignore()` to exclude properties or `.Map()` to customize individual mappings:

```csharp
OrderClone = CreateCloneMapper<Order>()
    .Ignore(d => d.Id)
    .Map(d => d.Lines, s => s.Lines.ToList());
```

Since `CreateCloneMapper` returns a standard `MapperBuilder<T, T>`, all mapper features apply: coverage validation, optional properties, `MapTo`, expression transformers, and LINQ projection.

### 10. Null Handling

All mappers treat a null source as a null destination — no exceptions. This applies to both in-memory object mapping and LINQ expression projection.

For object mapping, the compiled delegate performs an upfront null check and returns `null` immediately.

For expression projection, the top-level source gets no null check — the query root is never null. A nested `Map(src.X)` over a reference-type source is inlined behind a null guard, `src.X == null ? null : body`, compared against a typed null constant so EF Core folds it into a foreign-key `IS NULL` check.

When the nested source is a `FirstOrDefault()` / `SingleOrDefault()` call (with or without a predicate), optionally followed by a member chain (`seq.FirstOrDefault(predicate).Employee.Account`), the guard tests a scalar marker instead of the entity: `seq[.Where(predicate)][.Select(x => x.Employee.Account)].Select(e => e == null ? (int?)null : 1).FirstOrDefault() == null`. It has the semantics of `seq.FirstOrDefault() == null` (for a member chain, an empty sequence maps to `null` in memory instead of throwing), but translates to a scalar `(SELECT 1 … LIMIT 1) IS NULL` rather than an entity comparison, which EF Core translates by joining the subquery ranked with `ROW_NUMBER() OVER (PARTITION BY …)` when the compared entity owns types (`OwnsOne`). The guard keeps the `x == null ? null : body` shape so EF Core can still bind member access through it (`.Project(mapper).OrderBy(d => d.Nested.Name)`); an `Any()`-based test breaks that. The `defaultValue` overloads keep the plain null comparison.

**`NullHandling` (in-memory only).** The `NullHandling` mode decides what in-memory mapping does with a `null` nested source; it is set through `GlobalMapperOptions.SetNullHandling`, an override of `MapperContext.DefaultNullHandling`, or `MapperBuilder.SetNullHandling`, and each mapper applies its own mode to its own expressions, including when inlined into a parent. Nullability is read from nullable reference type annotations; a member without them never triggers `Strict`.

- `Lenient` (default) follows EF Core. A nested object maps to `null`. For a collection mapping whose body is an `Enumerable` chain over a reference-type source, a destination declared non-nullable gets the chain's root source coalesced with `Enumerable.Empty<T>()` (so `ToList` / `ToHashSet` / `ToDictionary` still yield the destination's type), and any other destination gets `source == null ? null : body`.
- `Strict` treats the annotations as a contract. A nested `Map(src.X)` whose source is declared non-nullable, or a collection whose source or destination is declared non-nullable, gets `source == null ? NullSource.Fail<T>(message) : body`, where the message names the mapper and the member. The failure is a call to a throwing helper, not a `throw` expression, and it is only emitted into expressions compiled for in-memory mapping.

**Member chains (in-memory only).** Before nested mappers are inlined, `NullPropagator` rewrites each member chain the way C# lowers `?.` (which expression trees do not allow): every link that can be `null` is evaluated once into a block variable, and the rest of the chain is built inside its non-null branch, so a `null` link short-circuits everything after it. On a `null` link a reference result is `null`, a value result converted straight to `T?` is lifted to `null`, and any other value result fails; under `Strict` a link declared non-nullable fails instead. Chains rooted in a captured value (closures, mapper references, variables) are left alone, and running before inlining means each nested mapper applies its own mode to its own body.

**Non-nullable destinations (in-memory only).** In both modes `null` never lands in a destination property declared non-nullable: after the collection guard, every binding to a reference-typed property declared non-nullable — the mapper's own and those of inline `new Dto { … }` initializers — becomes `value ?? NullSource.Fail<T>(message)`. Collections satisfy this by becoming empty under `Lenient`; nested objects, member chains and plain copies (`string?` into `string`) throw.

`MapTo` reuses the in-memory bodies, so `Deep` mode clears the destination for an empty or `null` result and throws under `Strict`; `DeepWithIdentity` reads its own source accessor and applies the same `Strict` check to it. LINQ projection emits no collection guard and no `Strict` check: EF Core never yields a `null` navigation collection, and cannot translate a coalesce (`src.Items ?? new List<T>()`) over one.

### 11. Mapper Inheritance

When mapping a single source type to a destination type hierarchy (e.g., `DocumentSummaryDto` → `DocumentDetailDto`), use `Inherit()` to reuse the base mapper's property mappings in derived mappers. This avoids duplicating shared mapping logic.

```csharp
public class DocumentMappers : MapperContext
{
    public Mapper<Document, DocumentSummaryDto> Summary { get; }
    public Mapper<Document, DocumentDetailDto> Detail { get; }

    public DocumentMappers()
    {
        Summary = CreateMapper<Document, DocumentSummaryDto>(src => new DocumentSummaryDto
        {
            Id     = src.Id,
            Title  = src.Title,
            Author = src.Author,
        })
        .Optional(dest => dest.Category, src => src.Category);

        // Inherits Id, Title, Author, and Category from Summary
        Detail = Inherit(Summary).For<DocumentDetailDto>()
            .Map(dest => dest.Content,   src => src.Content)
            .Map(dest => dest.CreatedAt, src => src.CreatedAt)
            .Optional(dest => dest.ReviewerName, src => src.ReviewedBy.Name);
    }
}
```

**How it works**:

- `Inherit(baseMapper)` returns an `InheritedMapperBuilder` pre-populated with the base mapper's property mappings (required, optional, and ignored).
- `.For<TDest>()` specifies the derived destination type. `TDest` must extend `TBase`.
- Chain additional `.Map()`, `.Optional()`, or `.Ignore()` calls to cover properties introduced by the derived type.
- Coverage validation runs against the full derived destination type — inherited properties are already accounted for.

**Derived source types**: use `.For<TDerivedSource, TDest>()` when both source and destination types are derived:

```csharp
// TechnicalDocument extends Document, TechnicalDocumentDto extends DocumentDetailDto
TechnicalDetail = Inherit(Summary).For<TechnicalDocument, TechnicalDocumentDto>()
    .Map(dest => dest.Content,   src => src.Content)
    .Map(dest => dest.CreatedAt, src => src.CreatedAt)
    .Map(dest => dest.Language,  src => src.Language);
```

Inherited source expressions remain valid because `TDerivedSource` inherits all members from `TSource`.

### 12. Expression Transformers

Expression transformers allow rewriting mapper expression trees during compilation — useful for replacing patterns that EF Core cannot translate (e.g., custom implicit conversions) with translatable equivalents.

Transformers implement `IExpressionTransformer` and run after nested mapper inlining but before variable substitution, in the order: **global → per-context → per-mapper**.

```csharp
public class CastTransformer : ExpressionVisitor, IExpressionTransformer
{
    public Expression Transform(Expression expression) => Visit(expression);

    protected override Expression VisitUnary(UnaryExpression node)
    {
        // Replace implicit conversions with explicit casts, etc.
        return base.VisitUnary(node);
    }
}
```

**Three registration levels:**

```csharp
// Global — shared across all contexts via DI
var globalOptions = new GlobalMapperOptions();
globalOptions.AddTransformer(new CastTransformer());
services.AddSingleton(globalOptions);

// Per-context — in the MapperContext constructor
public class AppMappers : MapperContext
{
    public AppMappers(GlobalMapperOptions globalOptions) : base(globalOptions)
    {
        AddTransformer(new MyContextTransformer());
        // ...
    }
}

// Per-mapper — on the builder
Order = CreateMapper<Order, OrderDto>(...)
    .WithTransformers(new MyMapperTransformer());
```

**Using `IOptions<GlobalMapperOptions>`:**

The library has no dependency on `Microsoft.Extensions.Options`, but since
`MapperContext` subclasses are user-defined, they can accept
`IOptions<GlobalMapperOptions>` and unwrap the value before passing it to the
base class:

```csharp
// Registration — in Program.cs / Startup
services.Configure<GlobalMapperOptions>(o =>
    o.AddTransformer(new CastTransformer()));
services.AddSingleton<AppMappers>();

// Context — accepts IOptions<> and unwraps
public class AppMappers : MapperContext
{
    public AppMappers(IOptions<GlobalMapperOptions> options) : base(options.Value)
    {
        // ...
    }
}
```

This integrates with the standard ASP.NET Core configuration pipeline while
keeping the core library dependency-free.

Transformers must preserve the `MemberInit` structure of the expression body and return an expression of the same type. Violations throw `InvalidOperationException` with a clear message.

### 13. MapTo — Mapping onto an Existing Object

`MapTo` assigns mapped properties onto a **pre-existing** destination instance rather than creating a new one. This is useful for:

- Patch / update flows where an entity is already tracked by EF Core
- Updating an existing DTO or view-model in place
- Scenarios where the caller owns the destination lifetime

```csharp
// Update an existing tracked entity from a command object
mapper.Order.MapTo(command, existingOrder);

// With a runtime variable
mapper.Order.MapTo(command, existingOrder, o => o.Set(mapper.CurrentUserId, userId));
```

**Behavior**:

- All required properties are always assigned — identical to the in-memory `Map` default.
- Optional properties are **also assigned** (the same `IncludeAll` rule that governs in-memory `Map` applies).
- Variables can be provided via `MapOptions`, same as `Map`.
- Nested scalar properties are **replaced** with a newly mapped object; the existing nested object is not recursively merged.
- Collection properties are handled according to their configured `CollectionMapToMode` (see below).
- If `source` is `null`, the call is a no-op — the destination is left unchanged.
- `destination` must not be `null`; passing `null` throws `ArgumentNullException`.

**Collection update modes** (configured via `MapToCollection` on the builder):

| Mode | Behaviour |
|---|---|
| `Shallow` (default) | Replace the collection reference with a newly mapped collection. Identical to `Map` behaviour. |
| `Deep` | Preserve the collection instance: clear it and re-add newly mapped items. The reference on the destination is unchanged. Useful for observable collections or data-binding scenarios. |
| `DeepWithIdentity` | Preserve both the collection instance and individual element instances that match by key. Existing items are updated via `MapTo`, new source items are mapped and added, unmatched destination items are removed. Critical for EF Core change-tracked collections. |

```csharp
// Deep — preserve collection instance
Order = CreateMapper<Order, OrderDto>(src => new OrderDto { ... })
    .MapToCollection<OrderLineDto>(dest => dest.Lines, CollectionMapToMode.Deep);

// DeepWithIdentity — preserve collection AND element instances
Order = CreateMapper<Order, OrderDto>(src => new OrderDto { ... })
    .MapToCollection(
        dest => dest.Lines,          // destination collection
        src  => src.Lines,           // raw source collection (pre-projection)
        OrderLine,                   // nested mapper (for Map + MapTo)
        srcKey:  src  => src.Id,     // source element key
        destKey: dest => dest.Id);   // destination element key
```

**In-memory only**: `MapTo` has no LINQ/EF Core equivalent. LINQ projections always produce new objects; merging into an existing tracked entity is a responsibility left to the application layer.

**Implementation**: builds a compiled `Action<TSource, TDest>` using a `BlockExpression` of `Expression.Assign` calls — one per mapped property — rather than the `MemberInitExpression` used by `Map`. Collection properties use runtime helpers (`CollectionUpdater.ReplaceContents` for Deep, `CollectionUpdater.MergeWithIdentity` for DeepWithIdentity) called from the compiled delegate.

### 14. EF Core Integration

The core library is provider-agnostic: `Project(mapper)` and `ToExpression()` emit plain expression trees any LINQ provider can consume. The companion package `ArchPillar.Extensions.Mapper.EntityFrameworkCore` adds query-time support that requires EF Core internals. It is registered once on the `DbContextOptionsBuilder`:

```csharp
options.UseArchPillarMapper();
```

`UseArchPillarMapper` takes no arguments and provides two capabilities. Mappers are never declared up front; each is resolved from the constant it appears as in the query expression.

#### Direct mapper calls in hand-written queries

`Project(mapper)` projects an entire row. To produce a custom projection where only some properties come from a mapper, call `Map()` / `Project()` directly inside a `Select` and finish with `ApplyMappers()`:

```csharp
db.Orders
    .Select(o => new OrderRow
    {
        OrderId = o.Id,                                        // hand-written
        Order   = mappers.Order.Map(o),                       // scalar mapper call
        Lines   = o.Lines.Project(mappers.OrderLine).ToList(), // collection mapper call
    })
    .ApplyMappers();
```

The rewrite replaces each `Map(src)` with the mapper's `ToExpression()` body (parameter-substituted with `src`, reference-type navigations null-guarded) and each `src.Project(mapper)` with `Enumerable.Select(src, projection)`. The LINQ provider then sees a single inlined `MemberInitExpression` — no delegate calls — and translates the whole query server-side. This mirrors the build-time inlining the core library performs inside mapper definitions (§4), extended to arbitrary user queries.

Optional properties and variables are requested at the call site via `ProjectionOptions`-aware overloads in the EF Core package:

```csharp
mappers.Order.Map(o, c => c.Include(m => m.CustomerName));
o.Lines.Project(mappers.OrderLine, c => c.Include(m => m.SupplierName));
```

##### `ApplyMappers()` and the automatic interceptor

`ApplyMappers()` is the supported path for mixed queries. It runs the rewrite at **query-construction time**, before EF Core's parameter extraction, so everything in the query can still be read and any variable or invoke boxes parameterize normally.

Queries that skip the call get the *same* rewrite from an `IQueryExpressionInterceptor` at query-compilation time. That is a convenience, not a second supported path: it runs **after** parameter extraction, which limits it in two ways, and each throws a clear error pointing to `ApplyMappers()`:

- **Mappers captured in a closure.** An `IEvaluatableExpressionFilterPlugin` keeps mapper accessors (and their `MapperContext`) from being parameterized, but it cannot protect what an accessor hangs off. EF Core lifts a compiler-generated closure into a query parameter, and an interceptor has no access to parameter values. A mapper reached through a field or primary constructor parameter hangs off `this`, a plain constant, so it stays readable.
- **Mappers that contain `Invoke`** (§4). The invoke box would be spliced in too late to be lifted into a query parameter, and EF rejects it as a captured constant.

Reaching a mapper through `this` has a cost of its own: `this` stays in the query, so EF Core's query cache key changes with it, and a handler created per request recompiles the query on every request. `ApplyMappers()` removes regular mappers from the query before EF Core sees it, so it has no such cost.

`ApplyMappers()` and the automatic interceptor share one rewriter; the differences are timing, and that `ApplyMappers()` leaves variable substitutions as funcletizable boxes rather than folding them to constants. Projecting a whole row with `.Project(mapper)` already runs at construction time and so needs no explicit call.

#### Enum mappers → flat SQL CASE

`EnumMapper.Map()` and `SymmetricEnumMapper.Map()` / `.MapReverse()` calls used directly in a query are translated by a custom `IMethodCallTranslator` into a flat SQL `CASE operand WHEN … THEN … END` with one branch per enum value, rather than the nested conditional chain emitted by the provider-agnostic path. This keeps SQL nesting shallow for enums with many values. Enum mapper tables are computed on demand the first time a given enum mapper is used in a query.

`ApplyMappers()` leaves these calls in the query for the translator, but replaces each accessor with the mapper it resolves to, as a constant, so the table can still be built after a closure has been parameterized. That constant is part of EF Core's query cache key, which is one more reason to register `MapperContext`s as singletons: a new mapper instance per request would recompile the query each time. Without `ApplyMappers()`, a captured enum mapper fails only until its table is stored, because the instance is needed only to build the table.

**Limitations**: the integration recognizes mappers reached through the `context.Mapper` access pattern; mappers reached only through a non-`MapperContext` facade are not inlined. Variable values bound at an inline call site bake in as constants captured at compile time.

---

## API Surface

### MapperContext

```csharp
public abstract class MapperContext
{
    protected MapperContext();
    protected MapperContext(GlobalMapperOptions? globalOptions);

    protected virtual CoverageValidation DefaultCoverageValidation
        => CoverageValidation.NonNullableProperties;

    protected virtual NullHandling DefaultNullHandling
        => NullHandling.Lenient;

    protected static MapperBuilder<TSource, TDest> CreateMapper<TSource, TDest>(
        Expression<Func<TSource, TDest>>? memberInitExpression = null);

    protected InheritedMapperBuilder<TSource, TBase> Inherit<TSource, TBase>(
        Mapper<TSource, TBase> baseMapper);

    protected static EnumMapper<TSource, TDest> CreateEnumMapper<TSource, TDest>(
        Func<TSource, TDest> mappingMethod)
        where TSource : struct, Enum
        where TDest   : struct, Enum;

    protected static SymmetricEnumMapper<TLeft, TRight> CreateSymmetricEnumMapper<TLeft, TRight>(
        Func<TLeft, TRight> forwardMethod)
        where TLeft  : struct, Enum
        where TRight : struct, Enum;

    protected MapperBuilder<T, T> CreateCloneMapper<T>();

    protected static Variable<T> CreateVariable<T>(string? name = null, T? defaultValue = default);

    protected void AddTransformer(IExpressionTransformer transformer);

    // Forces expression assembly and delegate compilation for every mapper
    // on this context. Call at the end of a subclass constructor to surface
    // errors at startup and eliminate cold-start latency.
    protected void EagerBuildAll();
}
```

### InheritedMapperBuilder&lt;TSource, TBase&gt;

```csharp
public sealed class InheritedMapperBuilder<TSource, TBase>
{
    // Derived destination type only (TDest must extend TBase)
    public MapperBuilder<TSource, TDest> For<TDest>() where TDest : TBase;

    // Both derived source and destination types
    public MapperBuilder<TDerivedSource, TDest> For<TDerivedSource, TDest>()
        where TDerivedSource : TSource
        where TDest          : TBase;
}
```

### MapperBuilder&lt;TSource, TDest&gt;

```csharp
public sealed class MapperBuilder<TSource, TDest>
{
    public MapperBuilder<TSource, TDest> Map<TValue>(
        Expression<Func<TDest, TValue>> dest,
        Expression<Func<TSource, TValue>> src);

    public MapperBuilder<TSource, TDest> Optional<TValue>(
        Expression<Func<TDest, TValue>> dest,
        Expression<Func<TSource, TValue>> src);

    public MapperBuilder<TSource, TDest> Ignore<TValue>(
        Expression<Func<TDest, TValue>> dest);

    public MapperBuilder<TSource, TDest> SetCoverageValidation(CoverageValidation mode);

    public MapperBuilder<TSource, TDest> SetNullHandling(NullHandling mode);

    public MapperBuilder<TSource, TDest> WithTransformers(params IExpressionTransformer[] transformers);

    // Collection MapTo mode configuration
    public MapperBuilder<TSource, TDest> MapToCollection<TItem>(
        Expression<Func<TDest, IEnumerable<TItem>>> destination,
        CollectionMapToMode mode);

    public MapperBuilder<TSource, TDest> MapToCollection<TSourceItem, TDestItem, TKey>(
        Expression<Func<TDest, IEnumerable<TDestItem>>> destination,
        Expression<Func<TSource, IEnumerable<TSourceItem>>> sourceCollection,
        Mapper<TSourceItem, TDestItem> nestedMapper,
        Func<TSourceItem, TKey> sourceKey,
        Func<TDestItem, TKey> destKey) where TKey : notnull;

    public Mapper<TSource, TDest> Build();

    public static implicit operator Mapper<TSource, TDest>(MapperBuilder<TSource, TDest> builder);
}
```

### Mapper&lt;TSource, TDest&gt;

```csharp
public sealed class Mapper<TSource, TDest>
{
    // Call-site mapping (optional params allowed)
    TDest? Map(TSource? source, Action<MapOptions<TDest>>? options = null);

    // Expression-safe single-item overload — no optional params, usable inside
    // member-init expressions and ToDictionary lambdas
    TDest? Map(TSource source);

    // Like Map, but opts out of expression-tree inlining: the call survives so a
    // LINQ provider invokes the mapper on the materialised source instead of
    // translating it (see §4)
    TDest? Invoke(TSource? source);

    // Maps onto an existing destination; no-op if source is null (see §9)
    void MapTo(TSource? source, TDest destination, Action<MapOptions<TDest>>? options = null);

    // Expression tree
    Expression<Func<TSource, TDest>> ToExpression(Action<ProjectionOptions<TDest>>? options = null);
}
```

### MapperExtensions

```csharp
public static class MapperExtensions
{
    // IQueryable<T> — server-side projection (EF Core)
    public static IQueryable<TDest> Project<TSource, TDest>(
        this IQueryable<TSource> query,
        Mapper<TSource, TDest> mapper,
        Action<ProjectionOptions<TDest>>? options = null);

    // IEnumerable<T> — expression-safe (no optional params), for use inside
    // member-init expressions; caller chooses output collection via ToList() etc.
    public static IEnumerable<TDest> Project<TSource, TDest>(
        this IEnumerable<TSource> source,
        Mapper<TSource, TDest> mapper);

    // IEnumerable<T> — standalone use with options
    public static IEnumerable<TDest> Project<TSource, TDest>(
        this IEnumerable<TSource> source,
        Mapper<TSource, TDest> mapper,
        Action<MapOptions<TDest>> options);
}
```

Call site examples:

```csharp
// EF Core query projection
var results = await dbContext.Orders
    .Where(o => o.IsActive)
    .Project(mapper.Order, o => o
        .Include(m => m.CustomerName)
        .Set(mapper.CurrentUserId, currentUser.Id))
    .ToListAsync();

// In-memory collection projection
var dtos = orders.Project(mapper.Order).ToList();

// Inside a parent mapper member-init expression
Order = CreateMapper<Order, OrderDto>(src => new OrderDto
{
    Lines      = src.Lines.Project(OrderLine).ToList(),
    Tags       = src.Tags.Project(TagMapper).ToHashSet(),
    Customer   = CustomerMapper.Map(src.Customer),                   // single object
    LookupById = src.Items.ToDictionary(i => i.Id, i => Item.Map(i)), // dictionary
});
```

### MapOptions / ProjectionOptions

```csharp
public sealed class MapOptions<TDest>
{
    public MapOptions<TDest> Set<T>(Variable<T> variable, T value);
}

public sealed class ProjectionOptions<TDest>
{
    public ProjectionOptions<TDest> Include<TValue>(Expression<Func<TDest, TValue>> optionalProp);
    public ProjectionOptions<TDest> Include(string path);
    public ProjectionOptions<TDest> Set<T>(Variable<T> variable, T value);
}
```

### Variable&lt;T&gt;

```csharp
public sealed class Variable<T>
{
    // Implicitly usable inside expressions — the library replaces it at projection time
    public static implicit operator T(Variable<T> variable);
}
```

### SymmetricEnumMapper<TLeft, TRight>

```csharp
public sealed class SymmetricEnumMapper<TLeft, TRight>
    where TLeft  : struct, Enum
    where TRight : struct, Enum
{
    // Forward: TLeft → TRight
    TRight Map(TLeft source);
    TRight? Map(TLeft? source);
    TRight Map(TLeft? source, TRight defaultValue);

    // Reverse: TRight → TLeft
    TLeft MapReverse(TRight source);
    TLeft? MapReverse(TRight? source);
    TLeft MapReverse(TRight? source, TLeft defaultValue);

    // Expression access
    Expression<Func<TLeft, TRight>> ToExpression();
    Expression<Func<TLeft?, TRight?>> ToNullableExpression();
    Expression<Func<TRight, TLeft>> ToReverseExpression();
    Expression<Func<TRight?, TLeft?>> ToReverseNullableExpression();

    // Inner mapper access
    EnumMapper<TLeft, TRight> Forward { get; }
    EnumMapper<TRight, TLeft> Reverse { get; }
}
```

### IExpressionTransformer

```csharp
public interface IExpressionTransformer
{
    Expression Transform(Expression expression);
}
```

### MethodCallTransformer

```csharp
public abstract class MethodCallTransformer : ExpressionVisitor, IExpressionTransformer
{
    public Expression Transform(Expression expression);
    protected abstract MethodInfo Method { get; }
    protected abstract Expression Replacement(
        Expression? instance, IReadOnlyList<Expression> arguments);
}
```

### CastTransformer<TSource, TTarget>

```csharp
public abstract class CastTransformer<TSource, TTarget> : ExpressionVisitor, IExpressionTransformer
{
    public Expression Transform(Expression expression);
    protected abstract Expression Replacement(Expression operand);
}
```

### GlobalMapperOptions

```csharp
public sealed class GlobalMapperOptions
{
    public IReadOnlyList<IExpressionTransformer> Transformers { get; }
    public GlobalMapperOptions AddTransformer(IExpressionTransformer transformer);

    public CoverageValidation DefaultCoverageValidation { get; }
    public GlobalMapperOptions SetCoverageValidation(CoverageValidation mode);

    public NullHandling DefaultNullHandling { get; }
    public GlobalMapperOptions SetNullHandling(NullHandling mode);
}
```

The implicit operator allows `Variable<int>` to appear directly in expression bodies (e.g., `src.OwnerId == CurrentUserId`) without casting. The `ExpressionVisitor` replaces occurrences of the variable's node with a `ConstantExpression` at call time.

---

## Expression Building

For LINQ projection the library constructs or adapts a `MemberInitExpression`:

```
src => new TDest
{
    Prop1 = <inline src expression>,
    Prop2 = <inline nested mapper MemberInitExpression>,
    ...
    OptionalProp = <only present when requested>
}
```

The pipeline applied before handing the expression to the LINQ provider:

1. **Nested mapper inlining** — `ExpressionVisitor` finds `Mapper<T,T>.Map()` calls and replaces them with the nested mapper's full expression tree (parameter-substituted).
2. **Optional property injection** — requested optional `MemberBinding`s are appended to the `MemberInitExpression`.
3. **Expression transformers** — global, per-context, and per-mapper `IExpressionTransformer` instances rewrite the expression tree (e.g., replacing implicit conversions with EF Core-translatable equivalents).
4. **Variable substitution** — `Variable<T>` nodes are replaced with `ConstantExpression` for the provided value, or `Expression.Default(typeof(T))` if not set.

---

## Error Handling & Validation

- Destination types must have a public parameterless constructor — validated at build time when `CreateMapper` is called. Constructor-based mapping (e.g., `src => new TDest(src.Id, src.Name)`) is not supported because EF Core cannot translate parameterized constructor calls in expression trees. If the destination type lacks a parameterless constructor or the member-init expression uses a parameterized constructor, an `InvalidOperationException` is thrown.
- Every destination property must appear in exactly one of: a member-init expression, a `.Map()` call, an `.Optional()` call, or an `.Ignore()` call. The API is designed so that **an unmapped destination property is not a reachable state** — the builder tracks coverage and throws at the point `.Build()` is called (implicit or explicit) if any property is unaccounted for.
- Attempting to inline a nested mapper that has not been built yet throws a clear exception identifying the property.
- Null safety: see §8.

---

## Traceability

Every artifact is a named C# symbol:

| Artifact | How to find usages |
| --- | --- |
| `mapper.Order` | Find All References on the property |
| `mapper.CurrentUserId` | Find All References on the property |
| Optional property `CustomerName` | Find All References on the lambda parameter |

No magic strings. No global registry. No `Map<OrderDto>(source)` where the mapper is selected invisibly.

---

## Project Structure

```
Mapper/
  src/
    Mapper/               # core library (abstractions + expression engine)
  tests/
    Mapper.Tests/         # unit + integration tests (EF Core in-memory provider)
  benchmarks/
    Mapper.Benchmarks/    # BenchmarkDotNet benchmarks (run with dotnet run -c Release)
  samples/
    Mapper.Samples/       # usage examples
```

---

## Target Frameworks

- .NET 10 and .NET 11 (`net10.0;net11.0`)
- C# 14 (`LangVersion 14.0`)

---

## Dependencies

- `System.Linq.Expressions` (built-in)
- Test project: `xUnit`, `Microsoft.EntityFrameworkCore.InMemory`

---

## Decisions

| Topic | Decision |
| --- | --- |
| **Eager vs lazy build** | Lazy — mappers compile on first use. Startup time is a priority; there is no upfront validation cost unless mappers are exercised. |
| **Ignore API** | Explicit — `.Ignore(dest => dest.Prop)` must be called for any destination property that is intentionally left unmapped. Silence is not acceptance. |
| **Collection handling** | Transparent — `IEnumerable<T>`, `List<T>`, and `ICollection<T>` are all handled without extra configuration. |
| **Optional on nested / collection types** | Supported via `ThenInclude`-style chaining (see §5). |
| **MapTo / merge** | In-memory only — maps onto an existing destination via a compiled `Action<TSource, TDest>`. No LINQ equivalent; merging into tracked EF Core entities is an application-layer concern. Nested objects are replaced, not recursively merged. Collection update mode is configurable: `Shallow` (default, replace reference), `Deep` (preserve collection, new elements), `DeepWithIdentity` (preserve collection + matching elements via key). |
| **Reverse mapping** | Supported for enums via `SymmetricEnumMapper<TLeft, TRight>` — bidirectional mapping from a single forward definition, validated for bijection at build time (see §8). |
| **Source generators** | On the roadmap — a Roslyn source generator that emits mapping delegates at compile time for zero-allocation object mapping is a target for a future milestone. |
| **Enum mapping** | Special-cased — defined as a plain method; the library generates a switch expression tree by enumerating all enum values (see §7). Nullable overloads support `TSource?` → `TDest?` and `TSource?` → `TDest` with a default value. |
| **Symmetric enum mapping** | `SymmetricEnumMapper<TLeft, TRight>` — bijective enum mapping with auto-derived reverse. Validates one-to-one constraint at build time (see §8). |
| **Clone mapper** | `CreateCloneMapper<T>()` — auto-wires identity mappings for all public settable properties. Returns a standard `MapperBuilder<T, T>` for customization (see §9). |
| **Null inputs** | All mappers return `null` for a null source. No configuration needed (see §10). |
| **Constructor-based mapping** | Not supported — destination types must have a public parameterless constructor. The library's core guarantee is "one definition, two modes": the same mapper drives both in-memory mapping and LINQ/EF Core expression projection. Parameterized constructors cannot be translated by EF Core, so allowing them would create mappers that silently fail at query time. If a use case does not need expression projection, a plain constructor call is simpler and more explicit than a mapper. |
| **Mapper inheritance** | Supported via `Inherit(baseMapper).For<TDerived>()` — copies base property mappings into a derived builder. Keeps DRY without hidden coupling; the inherited mappings are visible in the base mapper's definition. |
| **Expression transformers** | Three-level pipeline (global → per-context → per-mapper) with built-in `MethodCallTransformer` and `CastTransformer<TSource, TTarget>` base classes. Runs after inlining, before variable substitution. Must preserve `MemberInit` structure. |
| **EF Core integration** | Opt-in companion package (`ArchPillar.Extensions.Mapper.EntityFrameworkCore`, registered via `UseArchPillarMapper`). Inlines direct `Map()`/`Project()` calls inside hand-written queries and translates enum mapper calls to flat SQL `CASE` (see §14). The core library stays provider-agnostic and dependency-free. |
