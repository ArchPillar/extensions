namespace Commands.AotSample.Inventory;

// The sample's stock, in memory. A singleton the handlers write to and the
// checks read from to confirm what a dispatch did.
internal sealed class InMemoryItemStore
{
    private readonly Dictionary<Guid, StockItem> _items = [];

    public int Count => _items.Count;

    public Guid Create(string name, int quantity)
    {
        var item = new StockItem(Guid.NewGuid(), name, quantity);
        _items[item.Id] = item;
        return item.Id;
    }

    public StockItem? Find(Guid id)
    {
        return _items.GetValueOrDefault(id);
    }

    public void Remove(Guid id)
    {
        _items.Remove(id);
    }
}
