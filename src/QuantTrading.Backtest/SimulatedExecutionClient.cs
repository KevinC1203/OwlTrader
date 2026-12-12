namespace QuantTrading.Backtest;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class SimulatedExecutionClient : ISimulatedExecutionClient
{
    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken) =>
        Task.FromException(new NotSupportedException());

    public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}