using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

/// <summary>Non-blocking outbound broker I/O intents, enqueued from the Trading Core thread.</summary>
public interface IOutboundExecutionSink
{
    void EnqueueSubmit(Order order);

    void EnqueueCancel(OrderId orderId, BrokerClientId executionClientId);

    void EnqueueModify(OrderId orderId, BrokerClientId executionClientId, OrderModification modification);
}