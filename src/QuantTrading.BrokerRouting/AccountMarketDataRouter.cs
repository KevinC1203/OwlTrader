namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class AccountMarketDataRouter : IAccountMarketDataClient
{
    private readonly IReadOnlyDictionary<BrokerClientId, IDataClient> _clients;
    private readonly IAccountBindingCatalog _catalog;

    public AccountMarketDataRouter(
        IReadOnlyDictionary<BrokerClientId, IDataClient> clients,
        IAccountBindingCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(catalog);
        _clients = clients;
        _catalog = catalog;
    }

    public Task SubscribeAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        return ResolveClient(accountId).SubscribeAsync(instrumentId, dataType, cancellationToken);
    }

    public Task UnsubscribeAsync(
        AccountId accountId,
        InstrumentId instrumentId,
        MarketDataType dataType,
        CancellationToken cancellationToken)
    {
        return ResolveClient(accountId).UnsubscribeAsync(instrumentId, dataType, cancellationToken);
    }

    private IDataClient ResolveClient(AccountId accountId)
    {
        if (!_catalog.TryResolve(accountId, out var binding))
        {
            throw new InvalidOperationException($"No account binding for {accountId}.");
        }

        if (!_clients.TryGetValue(binding.DataClientId, out var client))
        {
            throw new InvalidOperationException($"No data client registered for {binding.DataClientId}.");
        }

        return client;
    }
}