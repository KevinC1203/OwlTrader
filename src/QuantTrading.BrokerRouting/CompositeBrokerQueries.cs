namespace QuantTrading.BrokerRouting;

using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class CompositeBrokerOrderQuery : IBrokerOrderQuery
{
    private readonly IReadOnlyDictionary<BrokerClientId, IBrokerOrderQuery> _queries;
    private readonly IAccountBindingCatalog _catalog;

    public CompositeBrokerOrderQuery(
        IReadOnlyDictionary<BrokerClientId, IBrokerOrderQuery> queries,
        IAccountBindingCatalog catalog)
    {
        _queries = queries;
        _catalog = catalog;
    }

    public Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId,
        CancellationToken cancellationToken)
    {
        if (!_catalog.TryResolve(accountId, out var binding))
        {
            return Task.FromResult<BrokerOrderSnapshot?>(null);
        }

        if (!_queries.TryGetValue(binding.ExecutionClientId, out var query))
        {
            return Task.FromResult<BrokerOrderSnapshot?>(null);
        }

        return query.TryGetByClientOrderIdAsync(accountId, clientOrderId, cancellationToken);
    }
}

public sealed class CompositeBrokerWorkingOrderQuery : IBrokerWorkingOrderQuery
{
    private readonly IReadOnlyDictionary<BrokerClientId, IBrokerWorkingOrderQuery> _queries;
    private readonly IAccountBindingCatalog _catalog;

    public CompositeBrokerWorkingOrderQuery(
        IReadOnlyDictionary<BrokerClientId, IBrokerWorkingOrderQuery> queries,
        IAccountBindingCatalog catalog)
    {
        _queries = queries;
        _catalog = catalog;
    }

    public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        if (!_catalog.TryResolve(accountId, out var binding)
            || !_queries.TryGetValue(binding.ExecutionClientId, out var query))
        {
            return Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>(Array.Empty<BrokerWorkingOrderSnapshot>());
        }

        return query.QueryWorkingOrdersAsync(accountId, cancellationToken);
    }
}

public sealed class CompositeBrokerFillHistoryQuery : IBrokerFillHistoryQuery
{
    private readonly IReadOnlyDictionary<BrokerClientId, IBrokerFillHistoryQuery> _queries;
    private readonly IAccountBindingCatalog _catalog;

    public CompositeBrokerFillHistoryQuery(
        IReadOnlyDictionary<BrokerClientId, IBrokerFillHistoryQuery> queries,
        IAccountBindingCatalog catalog)
    {
        _queries = queries;
        _catalog = catalog;
    }

    public Task<IReadOnlyList<Fill>> QueryRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        if (!_catalog.TryResolve(accountId, out var binding)
            || !_queries.TryGetValue(binding.ExecutionClientId, out var query))
        {
            return Task.FromResult<IReadOnlyList<Fill>>(Array.Empty<Fill>());
        }

        return query.QueryRecentFillsAsync(accountId, cancellationToken);
    }
}

public sealed class CompositeBrokerPositionQuery : IBrokerPositionQuery
{
    private readonly IReadOnlyDictionary<BrokerClientId, IBrokerPositionQuery> _queries;
    private readonly IAccountBindingCatalog _catalog;

    public CompositeBrokerPositionQuery(
        IReadOnlyDictionary<BrokerClientId, IBrokerPositionQuery> queries,
        IAccountBindingCatalog catalog)
    {
        _queries = queries;
        _catalog = catalog;
    }

    public Task<IReadOnlyList<BrokerPositionLine>> QueryPositionsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        if (!_catalog.TryResolve(accountId, out var binding))
        {
            return Task.FromResult<IReadOnlyList<BrokerPositionLine>>(Array.Empty<BrokerPositionLine>());
        }

        if (!_queries.TryGetValue(binding.ExecutionClientId, out var query))
        {
            return Task.FromResult<IReadOnlyList<BrokerPositionLine>>(Array.Empty<BrokerPositionLine>());
        }

        return query.QueryPositionsAsync(accountId, cancellationToken);
    }
}

public sealed class CompositeMarginRiskSnapshotProvider : IMarginRiskSnapshotProvider
{
    private readonly IReadOnlyDictionary<BrokerClientId, IMarginRiskSnapshotProvider> _providers;
    private readonly IAccountBindingCatalog _catalog;

    public CompositeMarginRiskSnapshotProvider(
        IReadOnlyDictionary<BrokerClientId, IMarginRiskSnapshotProvider> providers,
        IAccountBindingCatalog catalog)
    {
        _providers = providers;
        _catalog = catalog;
    }

    public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId)
    {
        if (!_catalog.TryResolve(accountId, out var binding))
        {
            return null;
        }

        return _providers.TryGetValue(binding.ExecutionClientId, out var provider)
            ? provider.TryGetSnapshot(accountId)
            : null;
    }
}