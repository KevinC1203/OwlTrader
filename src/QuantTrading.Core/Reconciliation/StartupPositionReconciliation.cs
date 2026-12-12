namespace QuantTrading.Core.Reconciliation;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;

public sealed class StartupPositionReconciliation
{
    private readonly TradingCache _cache;
    private readonly ExecutionEngine _execution;
    private readonly IBrokerPositionQuery _positionQuery;
    private readonly AccountId _accountId;

    public StartupPositionReconciliation(
        TradingCache cache,
        ExecutionEngine execution,
        IBrokerPositionQuery positionQuery,
        AccountId accountId)
    {
        _cache = cache;
        _execution = execution;
        _positionQuery = positionQuery;
        _accountId = accountId;
    }

    public async Task<PositionReconciliationService.Result> RunAsync(CancellationToken cancellationToken)
    {
        var brokerLines = await _positionQuery.QueryPositionsAsync(_accountId, cancellationToken).ConfigureAwait(false);
        var local = BuildLocalSignedLots();
        var inFlight = BuildInFlightSnapshots();
        return PositionReconciliationService.Evaluate(local, brokerLines, inFlight);
    }

    private Dictionary<InstrumentId, decimal> BuildLocalSignedLots()
    {
        var result = new Dictionary<InstrumentId, decimal>();
        foreach (var position in _cache.GetPositions(_accountId))
        {
            var signed = position.Side switch
            {
                PositionSide.Long => position.Quantity.Value,
                PositionSide.Short => -position.Quantity.Value,
                _ => 0,
            };
            result[position.InstrumentId] = result.GetValueOrDefault(position.InstrumentId) + signed;
        }

        return result;
    }

    private List<PositionReconciliationService.OrderInFlightSnapshot> BuildInFlightSnapshots()
    {
        var snapshots = new List<PositionReconciliationService.OrderInFlightSnapshot>();
        foreach (var order in _execution.GetOpenOrders())
        {
            if (order.AccountId != _accountId)
            {
                continue;
            }

            snapshots.Add(new PositionReconciliationService.OrderInFlightSnapshot(
                order.OrderId,
                order.InstrumentId,
                order.Status,
                order.FilledQuantity.Value,
                null));
        }

        return snapshots;
    }
}