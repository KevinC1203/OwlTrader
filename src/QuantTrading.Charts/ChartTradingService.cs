namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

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

    public async Task<string> PlaceOrderAsync(ChartPlaceOrderRequest request, CancellationToken cancellationToken)
    {
        if (DenyStockOrOption?.Invoke(request.Symbol) == true)
        {
            throw new InvalidOperationException("Stock and option orders are denied until REQ-013 is approved.");
        }

        var account = ResolveAccountId(request.Account);
        var orderRequest = ChartOrderMapper.ToOrderRequest(request, account);
        await _trading.SubmitManualOrderAsync(orderRequest, cancellationToken).ConfigureAwait(false);
        var match = _trading.GetOpenOrders(account)
            .FirstOrDefault(o => o.ClientOrderId.Value == orderRequest.ClientOrderId.Value);
        if (match is null)
        {
            match = _trading.GetOpenOrders(account)
                .OrderByDescending(o => o.UpdatedTimestamp.Value)
                .FirstOrDefault();
        }

        return match?.OrderId.Value ?? orderRequest.ClientOrderId.Value;
    }

    public async Task CancelOrderAsync(ChartCancelOrderRequest request, CancellationToken cancellationToken)
    {
        var account = ResolveAccountId(request.Account);
        _ = account;
        await _trading.CancelManualOrderAsync(new OrderId(request.OrderId), cancellationToken).ConfigureAwait(false);
    }

    public ChartTradingSnapshotDto GetSnapshot(AccountId accountId)
    {
        try
        {
            var exchange = _defaultExchange;
            var orders = _trading.GetOpenOrders(accountId)
                .Select(o => ChartOrderMapper.ToChartOrderRow(o, exchange))
                .ToList();
            var fills = _trading.GetOrdersWithFills(accountId)
                .Select(o => ChartOrderMapper.ToChartFillRow(o, exchange))
                .ToList();
            var positions = _trading.GetPositions(accountId)
                .Select(p => new ChartPositionRowDto(
                    Symbol: p.InstrumentId.Value,
                    Exchange: exchange,
                    Side: p.Quantity.Value > 0 ? "LONG" : p.Quantity.Value < 0 ? "SHORT" : "FLAT",
                    Qty: Math.Abs(p.Quantity.Value),
                    AvgPrice: p.AverageEntryPrice.Value,
                    UnrealizedPnl: p.UnrealizedPnL.Value))
                .ToList();
            return new ChartTradingSnapshotDto(orders, positions, fills);
        }
        catch (InvalidOperationException)
        {
            return new ChartTradingSnapshotDto([], [], []);
        }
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