namespace Oracle.Fakes;

public sealed class InMemoryOrderStore : IOrderStore
{
    private readonly HashSet<Guid> _orders = [];

    public int Count => _orders.Count;

    public Guid Create(string customerId, int quantity)
    {
        var id = Guid.NewGuid();
        _orders.Add(id);
        return id;
    }

    public bool Exists(Guid orderId)
    {
        return _orders.Contains(orderId);
    }

    public bool Cancel(Guid orderId)
    {
        return _orders.Remove(orderId);
    }
}
