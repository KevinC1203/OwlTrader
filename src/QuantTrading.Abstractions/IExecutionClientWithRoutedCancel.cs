using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

/// <summary>Execution client that cancels on a specific broker client (ADR-007).</summary>
public interface IExecutionClientWithRoutedCancel : IExecutionClient
{
    Task CancelOrderAsync(OrderId orderId, BrokerClientId executionClientId, CancellationToken cancellationToken);
}