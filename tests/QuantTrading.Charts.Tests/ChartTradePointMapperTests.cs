using QuantTrading.Charts;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class ChartTradePointMapperTests
{
    [Fact]
    public void REQ005_ChartTradePointMapper_LongRoundTrip_EmitsEntryAndExit()
    {
        var instrument = new InstrumentId("TX");
        var fills = new[]
        {
            MakeFill(instrument, OrderSide.Buy, 100m, 1m, 1_000_000_000L),
            MakeFill(instrument, OrderSide.Sell, 102m, 1m, 2_000_000_000L),
        };

        var points = ChartTradePointMapper.FromFills(fills, "backtest");

        Assert.Equal(2, points.Count);
        Assert.Equal(ChartTradePointKind.LongEntry, points[0].Kind);
        Assert.Equal(ChartTradePointKind.LongExit, points[1].Kind);
        Assert.Contains("多", points[0].Label, StringComparison.Ordinal);
        Assert.Contains("平多", points[1].Label, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ005_ChartTradePointMapper_ShortRoundTrip_EmitsEntryAndExit()
    {
        var instrument = new InstrumentId("TX");
        var fills = new[]
        {
            MakeFill(instrument, OrderSide.Sell, 100m, 1m, 1_000_000_000L),
            MakeFill(instrument, OrderSide.Buy, 98m, 1m, 2_000_000_000L),
        };

        var points = ChartTradePointMapper.FromFills(fills, "backtest");

        Assert.Equal(2, points.Count);
        Assert.Equal(ChartTradePointKind.ShortEntry, points[0].Kind);
        Assert.Equal(ChartTradePointKind.ShortExit, points[1].Kind);
    }

    private static Fill MakeFill(InstrumentId instrument, OrderSide side, decimal price, decimal qty, long eventNs) =>
        new()
        {
            FillId = new FillId(Guid.NewGuid().ToString("N")),
            OrderId = new OrderId(Guid.NewGuid().ToString("N")),
            InstrumentId = instrument,
            Price = new Price(price),
            Quantity = new Quantity(qty),
            Side = side,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
        };
}