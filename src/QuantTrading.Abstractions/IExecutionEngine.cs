using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IExecutionEngine
{
    void SubmitOrder(SubmitOrderCommand command);

    void CancelOrder(CancelOrderCommand command);

    void ModifyOrder(ModifyOrderCommand command);

    Order? GetOrder(OrderId orderId);

    IReadOnlyList<Order> GetOpenOrders();
}