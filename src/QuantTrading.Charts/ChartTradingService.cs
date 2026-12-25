namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;

public sealed class ChartTradingService
{
    private readonly ITradingApplicationService _trading;
    private readonly string _defaultExchange;

    public ChartTradingService(
        ITradingApplicationService trading,
        string defaultExchange)
    {
        _trading = trading ?? throw new ArgumentNullException(nameof(trading));
        _defaultExchange = defaultExchange;
    }

    public Func<string, bool>? DenyStockOrOption { get; init; }

    public Func<string, string?>? ResolveOutrightSymbol { get; init; }

    public IRuntimeLogSink? Logs { get; init; }

    public async Task<ManualTradingResult> PlaceOrderAsync(
        ChartPlaceOrderRequest request,
        CancellationToken cancellationToken)
    {
        if (DenyStockOrOption?.Invoke(request.Symbol) == true)
        {
            return ManualTradingResult.Reject("DENIED_ASSET", "Stock and option orders are denied until REQ-013 is approved.");
        }

        var account = ResolveAccountId(request.Account);
        var symbol = ResolveOutrightSymbol?.Invoke(request.Symbol) ?? request.Symbol;
        var normalized = request with { Symbol = symbol };
        var orderRequest = ChartOrderMapper.ToOrderRequest(normalized, account);
        Logs.LogApi(
            RuntimeLogLevel.Info,
            "ChartTrading",
            $"Place order {request.Side} {symbol} x{request.Qty}",
            new { request.Type, request.Symbol, account = account.Value });
        var result = await _trading.SubmitManualOrderAsync(orderRequest, cancellationToken).ConfigureAwait(false);
        if (!result.Accepted)
        {
            Logs.LogApi(RuntimeLogLevel.Warn, "ChartTrading", $"Place order rejected: {result.Message}", new { result.ErrorCode });
        }

        return result;
    }

    public async Task<ManualTradingResult> CancelOrderAsync(
        ChartCancelOrderRequest request,
        CancellationToken cancellationToken)
    {
        var account = ResolveAccountId(request.Account);
        Logs.LogApi(RuntimeLogLevel.Info, "ChartTrading", $"Cancel order {request.OrderId}", new { account = account.Value });
        var result = await _trading
            .CancelManualOrderAsync(new OrderId(request.OrderId), account, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Accepted)
        {
            Logs.LogApi(RuntimeLogLevel.Warn, "ChartTrading", $"Cancel rejected: {result.Message}", new { result.ErrorCode });
        }

        return result;
    }

    public async Task<ManualTradingResult> ModifyOrderAsync(
        OrderId orderId,
        ChartModifyOrderRequest request,
        CancellationToken cancellationToken)
    {
        var account = ResolveAccountId(request.Account);
        var modification = ChartOrderMapper.ToOrderModification(request);
        Logs.LogApi(RuntimeLogLevel.Info, "ChartTrading", $"Modify order {orderId.Value}", new { account = account.Value });
        var result = await _trading
            .ModifyManualOrderAsync(orderId, account, modification, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Accepted)
        {
            Logs.LogApi(RuntimeLogLevel.Warn, "ChartTrading", $"Modify rejected: {result.Message}", new { result.ErrorCode });
        }

        return result;
    }

    public async Task<ChartTradingSnapshotDto> GetSnapshotAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        try
        {
            var syncWarning = await TrySyncBrokerAsync(accountId, cancellationToken).ConfigureAwait(false);
            var exchange = _defaultExchange;
            var localOrders = _trading.GetOpenOrders(accountId)
                .Select(o => ChartOrderMapper.ToChartOrderRow(o, exchange))
                .ToList();
            var localFills = _trading.GetRecordedFills(accountId)
                .Select(f => ChartOrderMapper.ToChartFillRow(f, exchange))
                .Concat(_trading.GetOrdersWithFills(accountId)
                    .Select(o => ChartOrderMapper.ToChartFillRow(o, exchange)))
                .GroupBy(f => f.Id)
                .Select(g => g.First())
                .ToList();
            var localPositions = _trading.GetPositions(accountId)
                .Select(p => new ChartPositionRowDto(
                    Symbol: p.InstrumentId.Value,
                    Exchange: exchange,
                    Side: p.Quantity.Value > 0 ? "LONG" : p.Quantity.Value < 0 ? "SHORT" : "FLAT",
                    Qty: Math.Abs(p.Quantity.Value),
                    AvgPrice: p.AverageEntryPrice.Value,
                    UnrealizedPnl: p.UnrealizedPnL.Value))
                .ToList();

            var brokerOrders = await _trading.QueryBrokerWorkingOrdersAsync(accountId, cancellationToken)
                .ConfigureAwait(false);
            var brokerFills = await _trading.QueryBrokerRecentFillsAsync(accountId, cancellationToken)
                .ConfigureAwait(false);
            var orders = ChartTradingBrokerMerge.MergeOrders(localOrders, brokerOrders, exchange);
            var fills = ChartTradingBrokerMerge.MergeFills(localFills, brokerFills, exchange);
            var positions = localPositions;
            return new ChartTradingSnapshotDto(orders, positions, fills, syncWarning);
        }
        catch (InvalidOperationException)
        {
            return new ChartTradingSnapshotDto([], [], [], null);
        }
    }

    public ChartTradingSnapshotDto GetSnapshot(AccountId accountId) =>
        GetSnapshotAsync(accountId, CancellationToken.None).GetAwaiter().GetResult();

    private async Task<string?> TrySyncBrokerAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        if (!_trading.IsRuntimeActive)
        {
            return null;
        }

        var sync = await _trading.SyncBrokerTradingStateAsync(accountId, cancellationToken).ConfigureAwait(false);
        return sync.Success ? null : sync.Warning;
    }

    private AccountId ResolveAccountId(string? accountValue)
    {
        if (string.IsNullOrWhiteSpace(accountValue))
        {
            var accounts = _trading.GetTradingAccounts();
            if (accounts.Count == 0)
            {
                throw new InvalidOperationException("No trading account is available.");
            }

            return accounts[0].AccountId;
        }

        return new AccountId(accountValue);
    }
}