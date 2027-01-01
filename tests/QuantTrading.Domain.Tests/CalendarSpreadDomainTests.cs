namespace QuantTrading.Domain.Tests;

public sealed class CalendarSpreadDomainTests
{
    [Fact]
    public void REQ014_AC01_CalendarSpreadSymbol_ParsesNearBeforeFar_AndRejectsReversedMonths()
    {
        Assert.True(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/202608"), out var spread, out var err));
        Assert.NotNull(spread);
        Assert.Equal("TXF", spread!.ProductRoot);
        Assert.Equal("TXF202607", spread.NearLeg.Value);
        Assert.Equal("TXF202608", spread.FarLeg.Value);

        Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202608/202607"), out _, out err));
        Assert.Contains("near", err, StringComparison.OrdinalIgnoreCase);

        Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/202607"), out _, out _));
    }

    [Fact]
    public void REQ014_AC01_CalendarSpreadSymbol_ParsesHyphenatedAndFullRightLeg_AndRejectsMalformed()
    {
        Assert.True(CalendarSpreadSymbol.TryParse(new InstrumentId("TX-202607/202608"), out var hyphenated, out _));
        Assert.NotNull(hyphenated);
        Assert.Equal("TX", hyphenated!.ProductRoot);
        Assert.Equal("TX-202607", hyphenated.NearLeg.Value);
        Assert.Equal("202607", hyphenated.NearExpiryYyyyMm);
        Assert.Equal("TX-202608", hyphenated.FarLeg.Value);
        Assert.Equal("202608", hyphenated.FarExpiryYyyyMm);

        Assert.True(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/TXF202609"), out var fullRight, out _));
        Assert.NotNull(fullRight);
        Assert.Equal("TXF", fullRight!.ProductRoot);
        Assert.Equal("TXF202609", fullRight.FarLeg.Value);

        Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607/MXF202608"), out _, out _));
        Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202613/202614"), out _, out _));
        Assert.False(CalendarSpreadSymbol.TryParse(new InstrumentId("TXF202607"), out _, out _));
    }

    [Fact]
    public void REQ014_AC01_CalendarSpreadSymbol_CreateValidated_EnforcesNearBeforeFar()
    {
        var spread = CalendarSpreadSymbol.CreateValidated(
            new InstrumentId("TXF202607/202608"),
            new InstrumentId("TXF202607"),
            "202607",
            new InstrumentId("TXF202608"),
            "202608");

        Assert.Equal("TXF", spread.ProductRoot);
        Assert.Equal("202607", spread.NearExpiryYyyyMm);
        Assert.Equal("202608", spread.FarExpiryYyyyMm);

        Assert.Throws<ArgumentException>(() => CalendarSpreadSymbol.CreateValidated(
            new InstrumentId("TXF202608/202607"),
            new InstrumentId("TXF202608"),
            "202608",
            new InstrumentId("TXF202607"),
            "202607"));

        Assert.Throws<ArgumentException>(() => CalendarSpreadSymbol.CreateValidated(
            new InstrumentId("TXF202607/202607"),
            new InstrumentId("TXF202607"),
            "202607",
            new InstrumentId("TXF202607"),
            "202607"));
    }

    [Fact]
    public void REQ014_AC01_QuoteTick_SupportsOptionalFiveLevelDepth()
    {
        var levels = Enumerable.Range(1, 5)
            .Select(i => new OrderBookLevel(new Price(-10m - i), new Quantity(i)))
            .ToList();
        var tick = new QuoteTick
        {
            InstrumentId = new InstrumentId("TXF202607/202608"),
            BidPrice = new Price(-11m),
            AskPrice = new Price(-10m),
            BidSize = new Quantity(1m),
            AskSize = new Quantity(2m),
            Bids = levels,
            Asks = levels,
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        };
        Assert.Equal(5, tick.Bids!.Count);
        Assert.Equal(-11m, tick.Bids[0].Price.Value);

        var topOnlyTick = new QuoteTick
        {
            InstrumentId = new InstrumentId("TX-202607"),
            BidPrice = new Price(21000m),
            AskPrice = new Price(21001m),
            BidSize = new Quantity(3m),
            AskSize = new Quantity(4m),
            EventTimestamp = new UtcNanoseconds(2),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };
        Assert.Null(topOnlyTick.Bids);
        Assert.Null(topOnlyTick.Asks);
    }

    [Fact]
    public void REQ014_AC01_OrderRequestValidation_SpreadShapeAndSingleLegPositiveLimit()
    {
        var validSpread = new OrderRequest
        {
            InstrumentId = new InstrumentId("TXF202607"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1m),
            LimitPrice = new Price(-12.5m),
            TimeInForce = TimeInForce.ImmediateOrCancel,
            StrategyId = new StrategyId("spread"),
            ClientOrderId = new ClientOrderId("SP1"),
            SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Sell),
        };

        Assert.True(validSpread.IsSpreadOrder);
        OrderRequestValidation.ValidateShape(validSpread);
        OrderRequestValidation.ValidateShape(validSpread with { LimitPrice = Price.Zero });

        Assert.Throws<ArgumentException>(() =>
            OrderRequestValidation.ValidateShape(validSpread with
            {
                SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Buy),
            }));

        Assert.Throws<ArgumentException>(() =>
            OrderRequestValidation.ValidateShape(validSpread with
            {
                SecondLeg = new OrderSpreadLeg(new InstrumentId("TXF202608"), OrderSide.Unknown),
            }));

        var singleZero = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202607"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1m),
            LimitPrice = Price.Zero,
            StrategyId = new StrategyId("single"),
            ClientOrderId = new ClientOrderId("S1"),
        };

        Assert.False(singleZero.IsSpreadOrder);
        Assert.Throws<ArgumentException>(() => OrderRequestValidation.ValidateShape(singleZero));
        Assert.Throws<ArgumentException>(() =>
            OrderRequestValidation.ValidateShape(singleZero with { LimitPrice = new Price(-5m) }));
    }
}
