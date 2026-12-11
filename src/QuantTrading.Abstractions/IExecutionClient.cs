using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IExecutionClient
{
    Task ConnectAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    Task SubmitOrderAsync(Order order, CancellationToken cancellationToken);

    Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken);

    Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken);

    Task QueryOpenOrdersAsync(CancellationToken cancellationToken);

    Task QueryPositionsAsync(CancellationToken cancellationToken);

    Task QueryAccountAsync(CancellationToken cancellationToken);
}