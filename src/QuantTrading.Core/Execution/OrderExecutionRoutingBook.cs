namespace QuantTrading.Core.Execution;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class OrderExecutionRoutingBook : IOrderExecutionRoutingBook
{
    private readonly Dictionary<OrderId, BrokerClientId> _routes = new();

    public void Remember(OrderId orderId, BrokerClientId executionClientId) =>
        _routes[orderId] = executionClientId;

    public bool TryGet(OrderId orderId, out BrokerClientId executionClientId) =>
        _routes.TryGetValue(orderId, out executionClientId!);
}