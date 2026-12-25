namespace QuantTrading.Charts;

using QuantTrading.Domain;

public static class ChartOrderMapper
{
    public static readonly StrategyId ManualChartStrategyId = new("manual-chart");

    public const string TagSession = "fubon.session";
    public const string TagFutOptOrderType = "fubon.futOptOrderType";
    public const string TagPriceType = "fubon.priceType";
    public const string TagStockLotKind = "stock.lotKind";

    public static OrderRequest ToOrderRequest(ChartPlaceOrderRequest request, AccountId accountId)
    {
        ArgumentNullException.ThrowIfNull(request);
        var side = ParseSide(request.Side);
        var (orderType, priceTypeTag) = ParseType(request.Type);
        var clientToken = string.IsNullOrWhiteSpace(request.ClientToken)
            ? CompactClientOrderIdGenerator.Next('M').Value
            : request.ClientToken;

        var tags = BuildTags(request, priceTypeTag);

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
            TimeInForce = ParseTimeInForce(request.TimeInForce, orderType, priceTypeTag),
            Tags = tags,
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

    public static ChartOrderRowDto ToChartOrderRow(BrokerWorkingOrderSnapshot row, string exchange)
    {
        return new ChartOrderRowDto(
            Id: row.ClientOrderId?.Value ?? row.BrokerOrderKey,
            ClientToken: row.ClientOrderId?.Value,
            Symbol: row.InstrumentId.Value,
            Exchange: exchange,
            Side: row.Side == OrderSide.Buy ? "BUY" : "SELL",
            Type: row.Type,
            Status: row.Status,
            Qty: row.LeavesQuantity,
            Price: row.DisplayPrice ?? row.LimitPrice,
            OrderNo: row.OrderNo,
            MarketTypeDisplay: row.MarketTypeDisplay,
            OrderTypeDisplay: row.OrderTypeDisplay,
            PriceConditionDisplay: row.PriceConditionDisplay,
            AfterLot: row.AfterLot,
            FilledLot: row.FilledLot,
            RemainingLot: row.RemainingLot,
            LastTime: row.LastTime,
            ErrorMessage: row.ErrorMessage);
    }

    private static Dictionary<string, string>? BuildTags(ChartPlaceOrderRequest request, string? priceTypeTag)
    {
        Dictionary<string, string>? tags = null;
        void Add(string key, string value)
        {
            tags ??= new Dictionary<string, string>(StringComparer.Ordinal);
            tags[key] = value;
        }

        if (!string.IsNullOrWhiteSpace(request.SessionOverride))
        {
            Add(TagSession, request.SessionOverride);
        }

        if (!string.IsNullOrWhiteSpace(request.FutOptOrderType))
        {
            Add(TagFutOptOrderType, request.FutOptOrderType);
        }

        if (!string.IsNullOrWhiteSpace(priceTypeTag))
        {
            Add(TagPriceType, priceTypeTag);
        }

        if (!string.IsNullOrWhiteSpace(request.StockLotKind))
        {
            Add(TagStockLotKind, request.StockLotKind);
        }

        return tags;
    }

    private static OrderSide ParseSide(string side) =>
        side.ToUpperInvariant() switch
        {
            "BUY" => OrderSide.Buy,
            "SELL" => OrderSide.Sell,
            _ => throw new ArgumentException($"Unknown side '{side}'."),
        };

    private static (OrderType OrderType, string? PriceTypeTag) ParseType(string type) =>
        type.ToUpperInvariant() switch
        {
            "MARKET" => (OrderType.Market, null),
            "LIMIT" => (OrderType.Limit, null),
            "RANGE_MARKET" or "RANGE" => (OrderType.Market, "RangeMarket"),
            _ => throw new ArgumentException($"Unsupported order type '{type}' for OwlTrader MVP."),
        };

    private static TimeInForce ParseTimeInForce(string? value, OrderType orderType, string? priceTypeTag)
    {
        var defaultTif = priceTypeTag == "RangeMarket"
            ? "IOC"
            : orderType == OrderType.Market ? "IOC" : "DAY";
        var parsed = (value ?? defaultTif).ToUpperInvariant() switch
        {
            "DAY" or "ROD" => TimeInForce.Day,
            "IOC" => TimeInForce.ImmediateOrCancel,
            "FOK" => TimeInForce.FillOrKill,
            "GTC" => TimeInForce.GoodTillCanceled,
            _ => throw new ArgumentException($"Unsupported time in force '{value}'."),
        };

        if (orderType == OrderType.Market && parsed == TimeInForce.Day)
        {
            throw new ArgumentException("Market orders cannot use ROD/Day time in force.");
        }

        if (priceTypeTag == "RangeMarket" && parsed == TimeInForce.Day)
        {
            throw new ArgumentException("Range market orders cannot use ROD/Day time in force.");
        }

        return parsed;
    }

    public static ChartFillRowDto ToChartFillRow(Order order, string exchange) =>
        new(
            Id: order.OrderId.Value.ToString(),
            OrderId: order.OrderId.Value.ToString(),
            Symbol: order.InstrumentId.Value,
            Exchange: exchange,
            Side: order.Side == OrderSide.Buy ? "BUY" : "SELL",
            Qty: order.FilledQuantity.Value,
            Price: order.LimitPrice?.Value,
            Status: order.Status.ToString(),
            UpdatedAtUtcNs: order.UpdatedTimestamp.Value);

    public static ChartFillRowDto ToChartFillRow(Fill fill, string exchange) =>
        new(
            Id: fill.FillId.Value,
            OrderId: fill.OrderId.Value,
            Symbol: fill.InstrumentId.Value,
            Exchange: exchange,
            Side: fill.Side == OrderSide.Buy ? "BUY" : "SELL",
            Qty: fill.Quantity.Value,
            Price: fill.Price.Value,
            Status: "Filled",
            UpdatedAtUtcNs: fill.EventTimestamp.Value,
            FilledTimeDisplay: FormatUtcNs(fill.EventTimestamp.Value));

    private static string? FormatUtcNs(long utcNs)
    {
        var ms = utcNs / 1_000_000;
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch
        {
            return null;
        }
    }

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
    string? TimeInForce = null,
    string? SessionOverride = null,
    string? FutOptOrderType = null,
    string? StockLotKind = null);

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
    decimal? Price,
    string? OrderNo = null,
    string? MarketTypeDisplay = null,
    string? OrderTypeDisplay = null,
    string? PriceConditionDisplay = null,
    decimal? AfterLot = null,
    decimal? FilledLot = null,
    decimal? RemainingLot = null,
    string? LastTime = null,
    string? ErrorMessage = null);

public sealed record ChartPositionRowDto(
    string Symbol,
    string Exchange,
    string Side,
    decimal Qty,
    decimal AvgPrice,
    decimal? UnrealizedPnl,
    decimal? OrigLots = null,
    decimal? TradableLots = null,
    decimal? MarketPrice = null,
    string? Currency = null,
    string? PositionKindDisplay = null,
    string? OrderTypeDisplay = null);

public sealed record ChartFillRowDto(
    string Id,
    string OrderId,
    string Symbol,
    string Exchange,
    string Side,
    decimal Qty,
    decimal? Price,
    string Status,
    long UpdatedAtUtcNs,
    string? FilledTimeDisplay = null,
    string? MarketTypeDisplay = null,
    string? OrderTypeDisplay = null,
    decimal? FilledAvgPrice = null);

public sealed record ChartTradingSnapshotDto(
    IReadOnlyList<ChartOrderRowDto> Orders,
    IReadOnlyList<ChartPositionRowDto> Positions,
    IReadOnlyList<ChartFillRowDto> Fills,
    string? SyncWarning = null);