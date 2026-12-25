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
            TimeInForce = ParseTimeInForce(request.TimeInForce, orderType),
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

    private static TimeInForce ParseTimeInForce(string? value, OrderType orderType) =>
        (value ?? (orderType == OrderType.Market ? "IOC" : "DAY")).ToUpperInvariant() switch
        {
            "DAY" or "ROD" => TimeInForce.Day,
            "IOC" => TimeInForce.ImmediateOrCancel,
            "FOK" => TimeInForce.FillOrKill,
            "GTC" => TimeInForce.GoodTillCanceled,
            _ => throw new ArgumentException($"Unsupported time in force '{value}'."),
        };

    public static ChartFillRowDto ToChartFillRow(Order order, string exchange) =>
        ToChartFillRow(
            order.OrderId.Value.ToString(),
            order.OrderId.Value.ToString(),
            order.InstrumentId.Value,
            exchange,
            order.Side,
            order.FilledQuantity.Value,
            order.LimitPrice?.Value,
            order.Status.ToString(),
            order.UpdatedTimestamp.Value);

    public static ChartFillRowDto ToChartFillRow(Fill fill, string exchange) =>
        ToChartFillRow(
            fill.FillId.Value,
            fill.OrderId.Value,
            fill.InstrumentId.Value,
            exchange,
            fill.Side,
            fill.Quantity.Value,
            fill.Price.Value,
            "Filled",
            fill.EventTimestamp.Value);

    private static ChartFillRowDto ToChartFillRow(
        string id,
        string orderId,
        string symbol,
        string exchange,
        OrderSide side,
        decimal qty,
        decimal? price,
        string status,
        long updatedAtUtcNs) =>
        new(
            Id: id,
            OrderId: orderId,
            Symbol: symbol,
            Exchange: exchange,
            Side: side == OrderSide.Buy ? "BUY" : "SELL",
            Qty: qty,
            Price: price,
            Status: status,
            UpdatedAtUtcNs: updatedAtUtcNs);

    public static OrderModification ToOrderModification(ChartModifyOrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Price is null && request.Quantity is null)
        {
            throw new ArgumentException("At least one of price or quantity is required.");
        }

        return new OrderModification
        {
            NewLimitPrice = request.Price is decimal price ? new Price(price) : null,
            NewQuantity = request.Quantity is decimal qty ? new Quantity(qty) : null,
        };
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

public sealed record ChartModifyOrderRequest(
    decimal? Price,
    decimal? Quantity,
    string? Account);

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
    IReadOnlyList<ChartFillRowDto> Fills,
    string? SyncWarning = null);