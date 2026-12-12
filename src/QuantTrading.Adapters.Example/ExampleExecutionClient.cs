namespace QuantTrading.Adapters.Example;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ExampleExecutionClient : IExecutionClient
{
    private readonly Action<IExecutionIngressEvent> _postIngress;

    public ExampleExecutionClient(Action<IExecutionIngressEvent> postIngress) =>
        _postIngress = postIngress;

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        _postIngress(new BrokerOrderAcceptedIngress(order.OrderId));
        var fill = new Fill
        {
            FillId = new FillId($"ex-{order.OrderId.Value}"),
            OrderId = order.OrderId,
            InstrumentId = order.InstrumentId,
            Price = order.LimitPrice ?? new Price(0),
            Quantity = order.LeavesQuantity,
            Side = order.Side,
            Commission = new Money(0),
            Currency = "TWD",
            EventTimestamp = order.UpdatedTimestamp,
            ReceiveTimestamp = order.UpdatedTimestamp,
        };
        _postIngress(new BrokerFillReceivedIngress(fill, fill.FillId.Value));
        return Task.CompletedTask;
    }

    public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken)
    {
        _postIngress(new BrokerCancelSucceededIngress(orderId));
        return Task.CompletedTask;
    }

    public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken) =>
        Task.FromException(new NotSupportedException());

    public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}