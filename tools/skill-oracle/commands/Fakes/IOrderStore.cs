namespace Oracle.Fakes;

public interface IOrderStore
{
    Guid Create(string customerId, int quantity);

    bool Exists(Guid orderId);

    // False when no order has that id.
    bool Cancel(Guid orderId);
}
