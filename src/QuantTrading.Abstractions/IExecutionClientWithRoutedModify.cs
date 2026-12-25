using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IExecutionClientWithRoutedModify : IExecutionClient
{
    Task ModifyOrderAsync(
        OrderId orderId,
        BrokerClientId executionClientId,
        OrderModification modification,
        CancellationToken cancellationToken);
}