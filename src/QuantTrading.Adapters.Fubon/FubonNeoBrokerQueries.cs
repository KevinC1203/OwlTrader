namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class FubonNeoBrokerQueries : IBrokerOrderQuery, IBrokerPositionQuery, IMarginRiskSnapshotProvider, IBrokerWorkingOrderQuery, IBrokerFillHistoryQuery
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
            decimal? avg = row.price is double entry ? (decimal)entry : null;
            decimal? mark = decimal.TryParse(row.marketPrice, out var market) ? market : null;
            lines.Add(new BrokerPositionLine(
                FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol, row.expiryDate),
                signed,
                IsSpread: false,
                AveragePrice: avg,
                UnrealizedProfit: (decimal)row.profitOrLoss,
                MarketPrice: mark));
        }

        return lines;
    }

    public async Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOpt.GetOrderResults(_session.Account, null);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "GetOrderResults");
        if (response.data is null || response.data.Count == 0)
        {
            return [];
        }

        var rows = new List<BrokerWorkingOrderSnapshot>();
        foreach (var row in response.data)
        {
            if (!IsWorkingOrder(row))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.symbol) || string.IsNullOrWhiteSpace(row.expiryDate))
            {
                continue;
            }

            var instrument = FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol, row.expiryDate);
            var leaves = Math.Max(0, (row.lot ?? 0) - (row.filledLot ?? 0));
            rows.Add(new BrokerWorkingOrderSnapshot(
                BrokerOrderKey: row.orderNo ?? string.Empty,
                ClientOrderId: string.IsNullOrWhiteSpace(row.userDef) ? null : new ClientOrderId(row.userDef),
                InstrumentId: instrument,
                Side: row.buySell == BsAction.Sell ? OrderSide.Sell : OrderSide.Buy,
                Type: row.priceType == FutOptPriceType.Market ? "MARKET" : "LIMIT",
                LeavesQuantity: leaves,
                LimitPrice: row.price is double price ? (decimal)price : null,
                Status: MapWorkingStatus(row.status ?? 0),
                BrokerStatus: row.status ?? 0));
        }

        return rows;
    }

    public async Task<IReadOnlyList<Fill>> QueryRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        _ = accountId;
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, taipei).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
        var response = _session.Sdk.FutOpt.FilledHistory(_session.Account, FutOptMarketType.Future, today, today);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "FilledHistory");
        if (response.data is null || response.data.Count == 0)
        {
            return [];
        }

        var clock = () => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        return response.data.Select(row => FubonNeoFillCodec.ToDomainFill(row, accountId, clock)).ToList();
    }

    private static bool IsWorkingOrder(FutOptOrderResult row)
    {
        var status = row.status ?? 0;
        var leaves = (row.lot ?? 0) - (row.filledLot ?? 0);
        return leaves > 0 && status is 10 or 4 or 8;
    }

    private static string MapWorkingStatus(int status) =>
        status switch
        {
            10 => "Working",
            4 or 8 => "Pending",
            30 => "Canceled",
            50 => "Filled",
            90 => "Rejected",
            _ => $"Status{status}",
        };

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