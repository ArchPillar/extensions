using Microsoft.EntityFrameworkCore;

namespace ArchPillar.Extensions.Mapper;

/// <summary>
/// Verifies null-safe member chains (<c>s.A!.B</c>) and the non-nullable target rule for
/// in-memory mapping: a null link short-circuits the rest of the chain, a nullable target
/// receives <see langword="null"/>, and <see langword="null"/> never lands in a target
/// declared non-nullable. <see cref="NullHandling.Strict"/> additionally fails on a null
/// link declared non-nullable. LINQ projection is unaffected.
/// </summary>
public sealed class NullPropagationTests
{
    // -----------------------------------------------------------------------
    // Null link declared nullable
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullableLinkIntoNullableTargets_MapsToNull(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        SummaryDto? dest = mappers.Summary.Map(new OrderSource { Customer = null });

        Assert.NotNull(dest);
        Assert.Null(dest.CustomerName);
        Assert.Null(dest.City);
        Assert.Null(dest.Visits);
        Assert.Null(dest.UpperName);
    }

    [Fact]
    public void Map_NullableLinkInLongerChain_ShortCircuitsAtTheNullLink()
    {
        var mappers = new PropagationMappers(NullHandling.Lenient);
        var source = new OrderSource { Customer = new CustomerSource { Name = "Ann", Visits = 3, Address = null } };

        SummaryDto? dest = mappers.Summary.Map(source);

        Assert.Equal("Ann", dest.CustomerName);
        Assert.Null(dest.City);
        Assert.Equal(3, dest.Visits);
        Assert.Equal("ANN", dest.UpperName);
    }

    [Fact]
    public void Map_NonNullValues_MapNormally()
    {
        var mappers = new PropagationMappers(NullHandling.Strict);
        var source = new OrderSource
        {
            Customer = new CustomerSource { Name = "Ann", Visits = 7, Address = new AddressSource { City = "Oslo" } },
        };

        SummaryDto? dest = mappers.Summary.Map(source);

        Assert.Equal("Oslo", dest.City);
        Assert.Equal(7, dest.Visits);
    }

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullableLinkIntoNonNullableReferenceTarget_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.RequiredName.Map(new OrderSource { Customer = null }));

        Assert.Contains($"{nameof(RequiredNameDto)}.{nameof(RequiredNameDto.CustomerName)}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("declared non-nullable", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullableLinkIntoNonNullableValueTarget_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.RequiredVisits.Map(new OrderSource { Customer = null }));

        Assert.Contains($"{nameof(OrderSource)}.{nameof(OrderSource.Customer)}'", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullableLinkInsideLargerExpression_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        Assert.Throws<InvalidOperationException>(() => mappers.Regular.Map(new OrderSource { Customer = null }));
    }

    // -----------------------------------------------------------------------
    // Null link declared non-nullable (e.g. a forgotten Include)
    // -----------------------------------------------------------------------

    [Fact]
    public void Map_Lenient_NonNullableLinkIntoNullableTarget_MapsToNull()
    {
        var mappers = new PropagationMappers(NullHandling.Lenient);

        OwnerDto? dest = mappers.Owner.Map(new OrderSource { Owner = null! });

        Assert.NotNull(dest);
        Assert.Null(dest.OwnerName);
    }

    [Fact]
    public void Map_Strict_NonNullableLinkIntoNullableTarget_Throws()
    {
        var mappers = new PropagationMappers(NullHandling.Strict);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.Owner.Map(new OrderSource { Owner = null! }));

        Assert.Contains($"{nameof(OrderSource)}.{nameof(OrderSource.Owner)}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("NullHandling.Strict", ex.Message, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Null never lands in a non-nullable target
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullableStringIntoNonNullableString_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.Note.Map(new OrderSource { Note = null }));

        Assert.Contains($"{nameof(NoteDto)}.{nameof(NoteDto.Note)}'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_NullableStringWithValueIntoNonNullableString_Copies()
    {
        var mappers = new PropagationMappers(NullHandling.Lenient);

        Assert.Equal("hello", mappers.Note.Map(new OrderSource { Note = "hello" }).Note);
    }

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullNestedObjectIntoNonNullableTarget_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.RequiredCustomer.Map(new OrderSource { Customer = null }));

        Assert.Contains($"{nameof(RequiredCustomerDto)}.{nameof(RequiredCustomerDto.Customer)}'", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NullHandling.Lenient)]
    [InlineData(NullHandling.Strict)]
    public void Map_NullIntoNonNullableInlineInitializerTarget_Throws(NullHandling mode)
    {
        var mappers = new PropagationMappers(mode);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => mappers.Inline.Map(new OrderSource { Note = null }));

        Assert.Contains($"{nameof(InnerDto)}.{nameof(InnerDto.Text)}'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_NullableLinkInsideCollectionLambda_MapsElementToNull()
    {
        var mappers = new PropagationMappers(NullHandling.Lenient);
        var source = new OrderSource
        {
            Lines = [new LineSource { Product = new ProductSource { Name = "Pen" } }, new LineSource { Product = null }],
        };

        ProductNamesDto? dest = mappers.ProductNames.Map(source);

        Assert.Equal(["Pen", null], dest.Names);
    }

    // -----------------------------------------------------------------------
    // LINQ projection is unaffected
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Project_Strict_NullableNavigationChain_TranslatesToNullAsync()
    {
        DbContextOptions<PropagationDbContext> options = new DbContextOptionsBuilder<PropagationDbContext>()
            .UseSqlite("DataSource=:memory:")
            .Options;

        await using var db = new PropagationDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        db.Orders.AddRange(
            new OrderEntity { Id = 1, Customer = new CustomerEntity { Id = 1, Name = "Ann" } },
            new OrderEntity { Id = 2 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var mappers = new PropagationMappers(NullHandling.Strict);
        List<string?> names = await db.Orders
            .OrderBy(o => o.Id)
            .Project(mappers.Entity)
            .Select(d => d.CustomerName)
            .ToListAsync();

        Assert.Equal(["Ann", null], names);
    }
}

// ---------------------------------------------------------------------------
// Test-local models
// ---------------------------------------------------------------------------

file sealed class AddressSource
{
    public string City { get; set; } = "";
}

file sealed class CustomerSource
{
    public string Name { get; set; } = "";
    public int Visits { get; set; }
    public AddressSource? Address { get; set; }
}

file sealed class ProductSource
{
    public string Name { get; set; } = "";
}

file sealed class LineSource
{
    public ProductSource? Product { get; set; }
}

file sealed class OrderSource
{
    public CustomerSource? Customer { get; set; }
    public CustomerSource Owner { get; set; } = new();
    public string? Note { get; set; }
    public List<LineSource> Lines { get; set; } = [];
}

file sealed class SummaryDto
{
    public string? CustomerName { get; set; }
    public string? City { get; set; }
    public int? Visits { get; set; }
    public string? UpperName { get; set; }
}

file sealed class RequiredNameDto
{
    public string CustomerName { get; set; } = "";
}

file sealed class RequiredVisitsDto
{
    public int Visits { get; set; }
}

file sealed class RegularDto
{
    public bool IsRegular { get; set; }
}

file sealed class OwnerDto
{
    public string? OwnerName { get; set; }
}

file sealed class NoteDto
{
    public string Note { get; set; } = "";
}

file sealed class CustomerDto
{
    public required string Name { get; set; }
}

file sealed class RequiredCustomerDto
{
    public CustomerDto Customer { get; set; } = new() { Name = "" };
}

file sealed class InnerDto
{
    public string Text { get; set; } = "";
}

file sealed class InlineDto
{
    public InnerDto Inner { get; set; } = new();
}

file sealed class ProductNamesDto
{
    public List<string?> Names { get; set; } = [];
}

file sealed class EntityDto
{
    public string? CustomerName { get; set; }
}

internal sealed class CustomerEntity
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

internal sealed class OrderEntity
{
    public int Id { get; set; }
    public int? CustomerId { get; set; }
    public CustomerEntity? Customer { get; set; }
}

// ---------------------------------------------------------------------------
// Mappers
// ---------------------------------------------------------------------------

file sealed class PropagationMappers : MapperContext
{
    private readonly NullHandling _mode;

    public PropagationMappers(NullHandling mode)
    {
        _mode = mode;

        CustomerMapper = CreateMapper<CustomerSource, CustomerDto>(s => new CustomerDto { Name = s.Name });

        Summary = CreateMapper<OrderSource, SummaryDto>(s => new SummaryDto
        {
            CustomerName = s.Customer!.Name,
            City         = s.Customer.Address!.City,
            Visits       = s.Customer.Visits,
            UpperName    = s.Customer.Name.ToUpperInvariant(),
        });

        RequiredName   = CreateMapper<OrderSource, RequiredNameDto>(s => new RequiredNameDto { CustomerName = s.Customer!.Name });
        RequiredVisits = CreateMapper<OrderSource, RequiredVisitsDto>(s => new RequiredVisitsDto { Visits = s.Customer!.Visits });
        Regular        = CreateMapper<OrderSource, RegularDto>(s => new RegularDto { IsRegular = s.Customer!.Visits > 5 });
        Owner          = CreateMapper<OrderSource, OwnerDto>(s => new OwnerDto { OwnerName = s.Owner.Name });
        Note           = CreateMapper<OrderSource, NoteDto>(s => new NoteDto { Note = s.Note! });

        RequiredCustomer = CreateMapper<OrderSource, RequiredCustomerDto>(s => new RequiredCustomerDto
        {
            Customer = CustomerMapper.Map(s.Customer!),
        });

        Inline = CreateMapper<OrderSource, InlineDto>(s => new InlineDto
        {
            Inner = new InnerDto { Text = s.Note! },
        });

        ProductNames = CreateMapper<OrderSource, ProductNamesDto>(s => new ProductNamesDto
        {
            Names = s.Lines.Select(l => (string?)l.Product!.Name).ToList(),
        });

        Entity = CreateMapper<OrderEntity, EntityDto>(s => new EntityDto { CustomerName = s.Customer!.Name });
    }

    public Mapper<CustomerSource, CustomerDto> CustomerMapper { get; }
    public Mapper<OrderSource, SummaryDto> Summary { get; }
    public Mapper<OrderSource, RequiredNameDto> RequiredName { get; }
    public Mapper<OrderSource, RequiredVisitsDto> RequiredVisits { get; }
    public Mapper<OrderSource, RegularDto> Regular { get; }
    public Mapper<OrderSource, OwnerDto> Owner { get; }
    public Mapper<OrderSource, NoteDto> Note { get; }
    public Mapper<OrderSource, RequiredCustomerDto> RequiredCustomer { get; }
    public Mapper<OrderSource, InlineDto> Inline { get; }
    public Mapper<OrderSource, ProductNamesDto> ProductNames { get; }
    public Mapper<OrderEntity, EntityDto> Entity { get; }

    protected override NullHandling DefaultNullHandling => _mode;
}

internal sealed class PropagationDbContext(DbContextOptions<PropagationDbContext> options) : DbContext(options)
{
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderEntity>().HasOne(o => o.Customer).WithMany().HasForeignKey(o => o.CustomerId);
    }
}
