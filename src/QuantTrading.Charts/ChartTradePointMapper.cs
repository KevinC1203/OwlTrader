namespace QuantTrading.Charts;

using QuantTrading.Domain;

public enum ChartTradePointKind
{
    LongEntry,
    ShortEntry,
    LongExit,
    ShortExit,
}

public sealed record ChartTradePointDto(
    ChartTradePointKind Kind,
    long TimeUtcSeconds,
    decimal Price,
    decimal Quantity,
    string Label,
    string Source);

public static class ChartTradePointMapper
{
    public static IReadOnlyList<ChartTradePointDto> FromFills(IEnumerable<Fill> fills, string source)
    {
        ArgumentNullException.ThrowIfNull(fills);
        var ordered = fills.OrderBy(f => f.EventTimestamp.Value).ThenBy(f => f.FillId.Value).ToList();
        var points = new List<ChartTradePointDto>();
        decimal signedQty = 0m;

        foreach (var fill in ordered)
        {
            var qty = fill.Quantity.Value;
            if (qty <= 0m)
            {
                continue;
            }

            var time = ChartBarMapper.NanosecondsToUtcSeconds(fill.EventTimestamp.Value);
            var price = fill.Price.Value;

            if (fill.Side == OrderSide.Buy)
            {
                if (signedQty < 0m)
                {
                    points.Add(MakePoint(ChartTradePointKind.ShortExit, time, price, qty, source));
                }
                else if (signedQty == 0m)
                {
                    points.Add(MakePoint(ChartTradePointKind.LongEntry, time, price, qty, source));
                }

                signedQty += qty;
            }
            else if (fill.Side == OrderSide.Sell)
            {
                if (signedQty > 0m)
                {
                    points.Add(MakePoint(ChartTradePointKind.LongExit, time, price, qty, source));
                }
                else if (signedQty == 0m)
                {
                    points.Add(MakePoint(ChartTradePointKind.ShortEntry, time, price, qty, source));
                }

                signedQty -= qty;
            }
        }

        return points;
    }

    public static IReadOnlyList<ChartTradePointDto> FromChartFills(
        IEnumerable<ChartFillRowDto> fills,
        string instrumentId,
        string source)
    {
        ArgumentNullException.ThrowIfNull(fills);
        var domain = fills
            .Where(f => string.Equals(f.Symbol, instrumentId, StringComparison.OrdinalIgnoreCase))
            .Select((f, index) => new Fill
            {
                FillId = new FillId($"chart-{index}"),
                OrderId = new OrderId(f.Id),
                InstrumentId = new InstrumentId(f.Symbol),
                Price = new Price(f.Price ?? 0m),
                Quantity = new Quantity(f.Qty),
                Side = string.Equals(f.Side, "BUY", StringComparison.OrdinalIgnoreCase) ? OrderSide.Buy : OrderSide.Sell,
                Commission = Money.Zero,
                Currency = "TWD",
                EventTimestamp = new UtcNanoseconds(f.UpdatedAtUtcNs),
                ReceiveTimestamp = new UtcNanoseconds(f.UpdatedAtUtcNs),
            });
        return FromFills(domain, source);
    }

    private static ChartTradePointDto MakePoint(
        ChartTradePointKind kind,
        long timeUtcSeconds,
        decimal price,
        decimal quantity,
        string source) =>
        new(
            kind,
            timeUtcSeconds,
            price,
            quantity,
            FormatLabel(kind, price),
            source);

    public static string FormatLabel(ChartTradePointKind kind, decimal price)
    {
        var priceText = price.ToString("0.##");
        return kind switch
        {
            ChartTradePointKind.LongEntry => $"多 {priceText}",
            ChartTradePointKind.ShortEntry => $"空 {priceText}",
            ChartTradePointKind.LongExit => $"平多 {priceText}",
            ChartTradePointKind.ShortExit => $"平空 {priceText}",
            _ => $"平倉 {priceText}",
        };
    }
}