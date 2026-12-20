namespace Oracle.Fakes;

public sealed class InMemoryProductStore : IProductStore
{
    public List<Product> Products { get; } = [];

    public int AddRangeCalls { get; private set; }

    public void AddRange(IReadOnlyList<Product> products)
    {
        AddRangeCalls++;
        Products.AddRange(products);
    }
}
