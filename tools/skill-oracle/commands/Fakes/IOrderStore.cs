namespace Oracle.Fakes;

public interface IOrderStore
{
    Guid Create(string customerId, int quantity);

    // False when no order has that id.
    bool Cancel(Guid orderId);
}
