namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class RoutingExecutionClient : IExecutionClientWithRoutedCancel, IExecutionClientWithRoutedModify
{
    private readonly IReadOnlyDictionary<BrokerClientId, IExecutionClient> _clients;
    private readonly IAccountBindingCatalog _catalog;

    public RoutingExecutionClient(
        IReadOnlyDictionary<BrokerClientId, IExecutionClient> clients,
        IAccountBindingCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(catalog);
        _clients = clients;
        _catalog = catalog;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _clients.Values)
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _clients.Values)
        {
            await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var client = ResolveClientForOrder(order);
        return client.SubmitOrderAsync(order, cancellationToken);
    }

    public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Use CancelOrderAsync with BrokerClientId on the routed client.");

    public Task CancelOrderAsync(OrderId orderId, BrokerClientId executionClientId, CancellationToken cancellationToken)
    {
        return ResolveClient(executionClientId).CancelOrderAsync(orderId, cancellationToken);
    }

    public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Use ModifyOrderAsync with BrokerClientId on the routed client.");

    public Task ModifyOrderAsync(
        OrderId orderId,
        BrokerClientId executionClientId,
        OrderModification modification,
        CancellationToken cancellationToken) =>
        ResolveClient(executionClientId).ModifyOrderAsync(orderId, modification, cancellationToken);

    public async Task QueryOpenOrdersAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _clients.Values)
        {
            await client.QueryOpenOrdersAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task QueryPositionsAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _clients.Values)
        {
            await client.QueryPositionsAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task QueryAccountAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _clients.Values)
        {
            await client.QueryAccountAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private IExecutionClient ResolveClientForOrder(Order order)
    {
        if (order.AccountId is not { } accountId)
        {
            throw new InvalidOperationException("Order.AccountId is required for routed execution.");
        }

        if (!_catalog.TryResolve(accountId, out var binding))
        {
            throw new InvalidOperationException($"No account binding for {accountId}.");
        }

        return ResolveClient(binding.ExecutionClientId);
    }

    private IExecutionClient ResolveClient(BrokerClientId clientId)
    {
        if (!_clients.TryGetValue(clientId, out var client))
        {
            throw new InvalidOperationException($"No execution client registered for {clientId}.");
        }

        return client;
    }
}