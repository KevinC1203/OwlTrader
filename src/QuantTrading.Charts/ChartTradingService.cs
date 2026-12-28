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

    /// <summary>(chartSymbol, accountId) → execution instrument id.</summary>
    public Func<string, string?, string?>? ResolveOutrightSymbolForAccount { get; init; }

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
        var symbol = ResolveOutrightSymbolForAccount?.Invoke(request.Symbol, request.Account)
            ?? ResolveOutrightSymbol?.Invoke(request.Symbol)
            ?? request.Symbol;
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
            Logs.LogApi(RuntimeLogLevel.Error, "ChartTrading", $"Place order rejected: {result.Message}", new { result.ErrorCode });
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
            Logs.LogApi(RuntimeLogLevel.Error, "ChartTrading", $"Cancel rejected: {result.Message}", new { result.ErrorCode });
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
            Logs.LogApi(RuntimeLogLevel.Error, "ChartTrading", $"Modify rejected: {result.Message}", new { result.ErrorCode });
        }

        return result;
    }

    public async Task<ChartTradingSnapshotDto> GetSnapshotAsync(
        AccountId accountId,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var syncWarning = await TrySyncBrokerAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(syncWarning))
        {
            LogBrokerQueryFailure("SyncBrokerTradingState", syncWarning);
            warnings.Add(syncWarning);
        }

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

        IReadOnlyList<BrokerWorkingOrderSnapshot> brokerOrders;
        try
        {
            brokerOrders = await _trading.QueryBrokerWorkingOrdersAsync(accountId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogBrokerQueryFailure("QueryWorkingOrders", ex.Message);
            warnings.Add($"Working orders: {ex.Message}");
            brokerOrders = [];
        }

        IReadOnlyList<Fill> brokerFills;
        try
        {
            brokerFills = await _trading.QueryBrokerRecentFillsAsync(accountId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogBrokerQueryFailure("QueryRecentFills", ex.Message);
            warnings.Add($"Recent fills: {ex.Message}");
            brokerFills = [];
        }

        var orders = ChartTradingBrokerMerge.MergeOrders(localOrders, brokerOrders, exchange);
        var fills = ChartTradingBrokerMerge.MergeFills(localFills, brokerFills, exchange);
        var combinedWarning = warnings.Count > 0
            ? string.Join(" | ", warnings.Distinct(StringComparer.Ordinal))
            : null;
        return new ChartTradingSnapshotDto(orders, localPositions, fills, combinedWarning);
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

    private void LogBrokerQueryFailure(string operation, string message) =>
        Logs.LogApi(
            RuntimeLogLevel.Error,
            "ChartTrading",
            $"Broker {operation} failed: {message}",
            new { operation });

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