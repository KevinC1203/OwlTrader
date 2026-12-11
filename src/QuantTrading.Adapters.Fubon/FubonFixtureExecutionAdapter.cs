namespace QuantTrading.Adapters.Fubon;

using System.Threading.Channels;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>Skeleton execution adapter: records intents; does not call a real broker SDK.</summary>
public sealed class FubonFixtureExecutionAdapter : IExecutionClient
{
    private readonly Action<IExecutionIngressEvent> _postIngress;

    public FubonFixtureExecutionAdapter(Action<IExecutionIngressEvent> postIngress) =>
        _postIngress = postIngress;

    public Channel<Order> SubmittedOrders { get; } = Channel.CreateUnbounded<Order>();

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
    {
        await SubmittedOrders.Writer.WriteAsync(order, cancellationToken).ConfigureAwait(false);
        _postIngress(new BrokerOrderAcceptedIngress(order.OrderId));
    }

    public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken)
    {
        _postIngress(new BrokerCancelSucceededIngress(orderId));
        return Task.CompletedTask;
    }

    public Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken) =>
        Task.FromException(new NotSupportedException());

    public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}