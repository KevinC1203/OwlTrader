namespace QuantTrading.Charts;

using QuantTrading.Domain;

public static class ChartOrderMapper
{
    public static readonly StrategyId ManualChartStrategyId = new("manual-chart");

    public static OrderRequest ToOrderRequest(ChartPlaceOrderRequest request, AccountId accountId)
    {
        ArgumentNullException.ThrowIfNull(request);
        var side = ParseSide(request.Side);
        var orderType = ParseType(request.Type);
        var clientToken = string.IsNullOrWhiteSpace(request.ClientToken)
            ? Guid.NewGuid().ToString("N")
            : request.ClientToken;

        var order = new OrderRequest
        {
            InstrumentId = new InstrumentId(request.Symbol),
            Side = side,
            OrderType = orderType,
            Quantity = new Quantity(request.Qty),
            LimitPrice = orderType == OrderType.Limit ? new Price(request.Price ?? throw new ArgumentException("Limit orders require price.")) : null,
            AccountId = accountId,
            StrategyId = ManualChartStrategyId,
            ClientOrderId = new ClientOrderId(clientToken),
            TimeInForce = ParseTimeInForce(request.TimeInForce),
        };
        OrderRequestValidation.ValidateShape(order);
        return order;
    }

    public static ChartOrderRowDto ToChartOrderRow(Order order, string exchange)
    {
        return new ChartOrderRowDto(
            Id: order.OrderId.Value.ToString(),
            ClientToken: order.ClientOrderId.Value,
            Symbol: order.InstrumentId.Value,
            Exchange: exchange,
            Side: order.Side == OrderSide.Buy ? "BUY" : "SELL",
            Type: order.OrderType == OrderType.Market ? "MARKET" : "LIMIT",
            Status: order.Status.ToString(),
            Qty: order.LeavesQuantity.Value,
            Price: order.LimitPrice?.Value);
    }

    private static OrderSide ParseSide(string side) =>
        side.ToUpperInvariant() switch
        {
            "BUY" => OrderSide.Buy,
            "SELL" => OrderSide.Sell,
            _ => throw new ArgumentException($"Unknown side '{side}'."),
        };

    private static OrderType ParseType(string type) =>
        type.ToUpperInvariant() switch
        {
            "MARKET" => OrderType.Market,
            "LIMIT" => OrderType.Limit,
            _ => throw new ArgumentException($"Unsupported order type '{type}' for OwlTrader MVP."),
        };

    private static TimeInForce ParseTimeInForce(string? value) =>
        (value ?? "DAY").ToUpperInvariant() switch
        {
            "DAY" or "ROD" => TimeInForce.Day,
            "IOC" => TimeInForce.ImmediateOrCancel,
            "FOK" => TimeInForce.FillOrKill,
            "GTC" => TimeInForce.GoodTillCanceled,
            _ => throw new ArgumentException($"Unsupported time in force '{value}'."),
        };

    public static ChartFillRowDto ToChartFillRow(Order order, string exchange)
    {
        return new ChartFillRowDto(
            Id: order.OrderId.Value.ToString(),
            OrderId: order.OrderId.Value.ToString(),
            Symbol: order.InstrumentId.Value,
            Exchange: exchange,
            Side: order.Side == OrderSide.Buy ? "BUY" : "SELL",
            Qty: order.FilledQuantity.Value,
            Price: order.LimitPrice?.Value,
            Status: order.Status.ToString(),
            UpdatedAtUtcNs: order.UpdatedTimestamp.Value);
    }
}

public sealed record ChartPlaceOrderRequest(
    string Symbol,
    string Exchange,
    string Side,
    string Type,
    decimal Qty,
    decimal? Price,
    string? ClientToken,
    string? Account,
    string Mode,
    string? TimeInForce = null);

public sealed record ChartCancelOrderRequest(string OrderId, string? Account);

public sealed record ChartOrderRowDto(
    string Id,
    string? ClientToken,
    string Symbol,
    string Exchange,
    string Side,
    string Type,
    string Status,
    decimal Qty,
    decimal? Price);

public sealed record ChartPositionRowDto(
    string Symbol,
    string Exchange,
    string Side,
    decimal Qty,
    decimal AvgPrice,
    decimal? UnrealizedPnl);

public sealed record ChartFillRowDto(
    string Id,
    string OrderId,
    string Symbol,
    string Exchange,
    string Side,
    decimal Qty,
    decimal? Price,
    string Status,
    long UpdatedAtUtcNs);

public sealed record ChartTradingSnapshotDto(
    IReadOnlyList<ChartOrderRowDto> Orders,
    IReadOnlyList<ChartPositionRowDto> Positions,
    IReadOnlyList<ChartFillRowDto> Fills);