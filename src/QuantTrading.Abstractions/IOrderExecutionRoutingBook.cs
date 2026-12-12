using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

/// <summary>Core-thread orderId to execution client routing (ADR-007).</summary>
public interface IOrderExecutionRoutingBook
{
    void Remember(OrderId orderId, BrokerClientId executionClientId);

    bool TryGet(OrderId orderId, out BrokerClientId executionClientId);
}