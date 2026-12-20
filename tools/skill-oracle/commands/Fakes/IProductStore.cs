namespace Oracle.Fakes;

public sealed record Product(string Sku, string Name);

public interface IProductStore
{
    void AddRange(IReadOnlyList<Product> products);
}
