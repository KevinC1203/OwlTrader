namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class FubonNeoBrokerQueries : IBrokerOrderQuery, IBrokerPositionQuery, IMarginRiskSnapshotProvider, IBrokerWorkingOrderQuery, IBrokerFillHistoryQuery
{
    private static readonly TimeZoneInfo Taipei =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    private readonly FubonNeoSession _session;
    private readonly IAccountBindingCatalog _catalog;
    private readonly FubonNeoTokenBucket _queryBucket;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly IRuntimeLogSink? _logs;

    public FubonNeoBrokerQueries(
        FubonNeoSession session,
        IAccountBindingCatalog catalog,
        IInstrumentSpecificationSource? specifications = null,
        IRuntimeLogSink? logs = null)
    {
        _session = session;
        _catalog = catalog;
        _specifications = specifications;
        _logs = logs;
        _queryBucket = new FubonNeoTokenBucket(FubonNeoCapabilities.ReportedAccountQueryRatePerSecond);
    }

    private Account SdkAccount(AccountId accountId) => _session.ResolveSdkAccount(accountId, _catalog);

    public async Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sdkAccount = SdkAccount(accountId);
        if (IsStockAccount(sdkAccount))
        {
            return await TryGetStockByClientOrderIdAsync(accountId, clientOrderId).ConfigureAwait(false);
        }

        var response = _session.Sdk.FutOpt.GetOrderResults(sdkAccount, null);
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
            BrokerOrderLot = FubonNeoLotMath.EffectiveAfterLot(row),
            ErrorMessage = row.errorMessage,
        };
    }

    public async Task<IReadOnlyList<BrokerPositionLine>> QueryPositionsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sdkAccount = SdkAccount(accountId);
        if (IsStockAccount(sdkAccount))
        {
            var stockResponse = _session.Sdk.Accounting.Inventories(sdkAccount);
            FubonNeoResponseGuard.EnsureSuccess(stockResponse.isSuccess, stockResponse.message, "Stock.Inventories");
            return MapStockInventories(stockResponse.data);
        }

        var response = _session.Sdk.FutOptAccounting.QueryHybridPosition(sdkAccount);
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "QueryHybridPosition");
        if (response.data is null || response.data.Count == 0)
        {
            return [];
        }

        var lines = new List<BrokerPositionLine>();
        foreach (var row in response.data)
        {
            lines.AddRange(FubonHybridPositionMapper.MapHybrid(row, _specifications));
        }

        return lines;
    }

    public async Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryWorkingOrdersAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sdkAccount = SdkAccount(accountId);
        if (IsStockAccount(sdkAccount))
        {
            return await QueryStockWorkingOrdersAsync(accountId).ConfigureAwait(false);
        }

        var response = _session.Sdk.FutOpt.GetOrderResults(sdkAccount, null);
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

            rows.Add(MapFutOptWorking(row));
        }

        return rows;
    }

    public async Task<IReadOnlyList<Fill>> QueryRecentFillsAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sdkAccount = SdkAccount(accountId);
        var (start, end) = RecentFillDateRangeTaipei();
        var clock = () => new UtcNanoseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);

        if (IsStockAccount(sdkAccount))
        {
            var stockResponse = _session.Sdk.Stock.FilledHistory(sdkAccount, start, end);
            FubonNeoResponseGuard.EnsureSuccess(stockResponse.isSuccess, stockResponse.message, "Stock.FilledHistory");
            if (stockResponse.data is null || stockResponse.data.Count == 0)
            {
                return [];
            }

            return stockResponse.data
                .Select(row => FubonNeoFillCodec.ToDomainFill(row, accountId, clock))
                .ToList();
        }

        return FubonNeoFutOptFilledHistoryAggregator.Query(
            marketType =>
            {
                var response = _session.Sdk.FutOpt.FilledHistory(sdkAccount, marketType, start, end);
                return new FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt(
                    response.isSuccess,
                    response.message,
                    response.data);
            },
            accountId,
            start,
            end,
            _specifications,
            _logs,
            clock);
    }

    private BrokerWorkingOrderSnapshot MapFutOptWorking(FutOptOrderResult row)
    {
        var instrument = FubonNeoInstrumentCodec.FromBrokerSymbol(row.symbol!, row.expiryDate!, _specifications);
        var effective = FubonNeoLotMath.EffectiveAfterLot(row);
        var filled = row.filledLot ?? 0;
        var remaining = FubonNeoLotMath.RemainingLots(row);
        var priceCondition =
            $"{FubonBrokerDisplayMapper.PriceTypeLabel(row.priceType)} + {FubonBrokerDisplayMapper.TimeInForceLabel(row.timeInForce)}";
        var displayPrice = row.afterPrice ?? row.price;
        return new BrokerWorkingOrderSnapshot(
            BrokerOrderKey: row.orderNo ?? string.Empty,
            ClientOrderId: string.IsNullOrWhiteSpace(row.userDef) ? null : new ClientOrderId(row.userDef),
            InstrumentId: instrument,
            Side: row.buySell == BsAction.Sell ? OrderSide.Sell : OrderSide.Buy,
            Type: row.priceType == FutOptPriceType.Market ? "MARKET" : "LIMIT",
            LeavesQuantity: remaining,
            LimitPrice: displayPrice is double price ? (decimal)price : null,
            Status: MapWorkingStatus(row.status ?? 0),
            BrokerStatus: row.status ?? 0,
            OrderNo: row.orderNo,
            MarketTypeDisplay: FubonBrokerDisplayMapper.MarketTypeLabel(row.marketType),
            OrderTypeDisplay: FubonBrokerDisplayMapper.FutOptOrderTypeLabel(row.orderType),
            PriceConditionDisplay: priceCondition,
            AfterLot: effective,
            FilledLot: filled,
            RemainingLot: remaining,
            LastTime: row.lastTime,
            ErrorMessage: row.errorMessage,
            DisplayPrice: displayPrice is double dp ? (decimal)dp : null);
    }

    private async Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryStockWorkingOrdersAsync(AccountId accountId)
    {
        var response = _session.Sdk.Stock.GetOrderResults(SdkAccount(accountId));
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "Stock.GetOrderResults");
        if (response.data is null || response.data.Count == 0)
        {
            return [];
        }

        var rows = new List<BrokerWorkingOrderSnapshot>();
        foreach (var row in response.data)
        {
            var afterQty = row.afterQty ?? row.quantity ?? 0;
            var filled = row.filledQty ?? 0;
            var remaining = Math.Max(0, afterQty - filled);
            if (remaining <= 0 || row.status is not (10 or 4 or 8))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.stockNo))
            {
                continue;
            }

            var priceCondition =
                $"{FubonBrokerDisplayMapper.StockPriceTypeLabel(row.priceType)} + {FubonBrokerDisplayMapper.TimeInForceLabel(row.timeInForce)}";
            rows.Add(new BrokerWorkingOrderSnapshot(
                BrokerOrderKey: row.orderNo ?? string.Empty,
                ClientOrderId: string.IsNullOrWhiteSpace(row.userDef) ? null : new ClientOrderId(row.userDef),
                InstrumentId: new InstrumentId(row.stockNo),
                Side: row.buySell == BsAction.Sell ? OrderSide.Sell : OrderSide.Buy,
                Type: row.priceType == PriceType.Market ? "MARKET" : "LIMIT",
                LeavesQuantity: remaining,
                LimitPrice: (decimal?)(row.afterPrice ?? row.price),
                Status: MapWorkingStatus(row.status ?? 0),
                BrokerStatus: row.status ?? 0,
                OrderNo: row.orderNo,
                MarketTypeDisplay: FubonBrokerDisplayMapper.StockMarketTypeLabel(row.marketType),
                OrderTypeDisplay: FubonBrokerDisplayMapper.FutOptOrderTypeLabel(null),
                PriceConditionDisplay: priceCondition,
                AfterLot: afterQty,
                FilledLot: filled,
                RemainingLot: remaining,
                LastTime: row.lastTime,
                ErrorMessage: row.errorMessage,
                DisplayPrice: (decimal?)(row.afterPrice ?? row.price)));
        }

        return await Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>(rows);
    }

    private async Task<BrokerOrderSnapshot?> TryGetStockByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId)
    {
        var response = _session.Sdk.Stock.GetOrderResults(SdkAccount(accountId));
        FubonNeoResponseGuard.EnsureSuccess(response.isSuccess, response.message, "Stock.GetOrderResults");
        var row = response.data?.FirstOrDefault(r =>
            string.Equals(r.userDef, clientOrderId.Value, StringComparison.Ordinal));
        if (row is null)
        {
            return null;
        }

        return await Task.FromResult(new BrokerOrderSnapshot
        {
            ClientOrderId = clientOrderId,
            BrokerStatus = row.status ?? 0,
            BrokerFilledLot = row.filledQty ?? 0,
            BrokerOrderLot = (int)(row.afterQty ?? row.quantity ?? 0),
            ErrorMessage = row.errorMessage,
        });
    }

    private static IReadOnlyList<BrokerPositionLine> MapStockInventories(IReadOnlyList<Inventory>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return [];
        }

        var lines = new List<BrokerPositionLine>();
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.stockNo) || row.tradableQty <= 0)
            {
                continue;
            }

            var avg = row.buyQty > 0 ? (decimal)(row.buyValue / row.buyQty) : (decimal?)null;
            lines.Add(new BrokerPositionLine(
                new InstrumentId(row.stockNo),
                row.tradableQty,
                IsSpread: false,
                AveragePrice: avg,
                TradableLots: row.tradableQty,
                OrigLots: row.todayQty,
                Currency: "TWD",
                PositionKindDisplay: row.orderType.ToString()));
        }

        return lines;
    }

    private static bool IsWorkingOrder(FutOptOrderResult row)
    {
        var status = row.status ?? 0;
        var leaves = FubonNeoLotMath.RemainingLots(row);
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

    private static (string Start, string End) RecentFillDateRangeTaipei()
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Taipei);
        var today = now.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
        var yesterday = now.AddDays(-1).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
        return (yesterday, today);
    }

    private static bool IsStockAccount(Account sdkAccount) =>
        sdkAccount.accountType.Equals("stock", StringComparison.OrdinalIgnoreCase);

    public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId)
    {
        var sdkAccount = SdkAccount(accountId);
        if (IsStockAccount(sdkAccount))
        {
            return null;
        }

        var response = _session.Sdk.FutOptAccounting.QueryMarginEquity(sdkAccount);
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