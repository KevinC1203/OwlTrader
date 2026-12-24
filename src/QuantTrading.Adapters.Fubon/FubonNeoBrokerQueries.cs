namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class FubonNeoBrokerQueries : IBrokerOrderQuery, IBrokerPositionQuery, IMarginRiskSnapshotProvider
{
    private readonly FubonNeoSession _session;
    private readonly FubonNeoTokenBucket _queryBucket;

    public FubonNeoBrokerQueries(FubonNeoSession session)
    {
        _session = session;
        _queryBucket = new FubonNeoTokenBucket(FubonNeoCapabilities.ReportedAccountQueryRatePerSecond);
    }

    public async Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOpt.GetOrderResults(_session.Account, null);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "GetOrderResults");
        if (response.data is null)
        {
            return null;
        }

        var row = response.data.FirstOrDefault(r =>
            string.Equals(r.userDef, clientOrderId.Value, StringComparison.Ordinal));
        if (row is null)
        {
            return null;
        }

        return new BrokerOrderSnapshot
        {
            ClientOrderId = clientOrderId,
            BrokerStatus = row.status ?? 0,
            BrokerFilledLot = row.filledLot ?? 0,
            BrokerOrderLot = row.lot,
            ErrorMessage = row.errorMessage,
        };
    }

    public async Task<IReadOnlyList<BrokerPositionLine>> QueryPositionsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOptAccounting.QuerySinglePosition(_session.Account);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "QuerySinglePosition");
        if (response.data is null || response.data.Count == 0)
        {
            return [];
        }

        var lines = new List<BrokerPositionLine>();
        foreach (var row in response.data)
        {
            var lots = (decimal)row.tradableLot;
            var signed = row.buySell == BsAction.Sell ? -lots : lots;
            lines.Add(new BrokerPositionLine(
                FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol, row.expiryDate),
                signed,
                IsSpread: false));
        }

        return lines;
    }

    public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId)
    {
        _ = accountId;
        var response = _session.Sdk.FutOptAccounting.QueryMarginEquity(_session.Account);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "QueryMarginEquity");
        if (response.data is null || response.data.Count == 0)
        {
            return null;
        }

        var row = response.data[0];
        var equity = (decimal)row.todayEquity;
        var margin = (decimal)row.initialMargin + (decimal)row.maintenanceMargin;
        return new MarginRiskSnapshot(equity, margin);
    }
}