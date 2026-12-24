namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class BrokerRuntimeRegistry
{
    private readonly Dictionary<BrokerClientId, IExecutionClient> _execution = new();
    private readonly Dictionary<BrokerClientId, IDataClient> _marketData = new();
    private readonly Dictionary<BrokerClientId, IBrokerOrderQuery> _orderQueries = new();
    private readonly Dictionary<BrokerClientId, IBrokerWorkingOrderQuery> _workingOrderQueries = new();
    private readonly Dictionary<BrokerClientId, IBrokerFillHistoryQuery> _fillHistoryQueries = new();
    private readonly Dictionary<BrokerClientId, IBrokerPositionQuery> _positionQueries = new();
    private readonly Dictionary<BrokerClientId, IMarginRiskSnapshotProvider> _marginProviders = new();

    public void Register(
        BrokerClientId clientId,
        IExecutionClient execution,
        IDataClient? marketData = null,
        IBrokerOrderQuery? orderQuery = null,
        IBrokerPositionQuery? positionQuery = null,
        IMarginRiskSnapshotProvider? marginProvider = null)
    {
        _execution[clientId] = execution;
        if (marketData is not null)
        {
            _marketData[clientId] = marketData;
        }

        if (orderQuery is not null)
        {
            _orderQueries[clientId] = orderQuery;
            if (orderQuery is IBrokerWorkingOrderQuery working)
            {
                _workingOrderQueries[clientId] = working;
            }

            if (orderQuery is IBrokerFillHistoryQuery fills)
            {
                _fillHistoryQueries[clientId] = fills;
            }
        }

        if (positionQuery is not null)
        {
            _positionQueries[clientId] = positionQuery;
        }

        if (marginProvider is not null)
        {
            _marginProviders[clientId] = marginProvider;
        }
    }

    public RoutingExecutionClient CreateRoutingExecutionClient(IAccountBindingCatalog catalog) =>
        new(_execution, catalog);

    public AccountMarketDataRouter CreateAccountMarketDataRouter(IAccountBindingCatalog catalog) =>
        new(_marketData, catalog);

    public CompositeBrokerOrderQuery CreateCompositeOrderQuery(IAccountBindingCatalog catalog) =>
        new(_orderQueries, catalog);

    public CompositeBrokerPositionQuery CreateCompositePositionQuery(IAccountBindingCatalog catalog) =>
        new(_positionQueries, catalog);

    public CompositeBrokerWorkingOrderQuery CreateCompositeWorkingOrderQuery(IAccountBindingCatalog catalog) =>
        new(_workingOrderQueries, catalog);

    public CompositeBrokerFillHistoryQuery CreateCompositeFillHistoryQuery(IAccountBindingCatalog catalog) =>
        new(_fillHistoryQueries, catalog);

    public bool TryGetExecution(BrokerClientId clientId, out IExecutionClient client) =>
        _execution.TryGetValue(clientId, out client!);

    public CompositeMarginRiskSnapshotProvider CreateCompositeMarginProvider(IAccountBindingCatalog catalog) =>
        new(_marginProviders, catalog);

    public async Task ConnectAllAsync(CancellationToken cancellationToken)
    {
        var connectedExecution = new HashSet<IExecutionClient>();
        foreach (var client in _execution.Values)
        {
            if (connectedExecution.Add(client))
            {
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var connectedData = new HashSet<IDataClient>();
        foreach (var client in _marketData.Values)
        {
            if (connectedData.Add(client))
            {
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task DisconnectAllAsync(CancellationToken cancellationToken)
    {
        foreach (var client in _marketData.Values)
        {
            await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var client in _execution.Values)
        {
            await client.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}