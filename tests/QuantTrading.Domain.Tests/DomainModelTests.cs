namespace QuantTrading.Domain.Tests;

public sealed class DomainModelTests
{
    [Fact]
    public void Domain_InstrumentId_rejects_whitespace()
    {
        Assert.Throws<ArgumentException>(() => _ = new InstrumentId("  "));
    }

    [Fact]
    public void Domain_EventId_rejects_empty_guid()
    {
        Assert.Throws<ArgumentException>(() => _ = new EventId(Guid.Empty));
    }

    [Fact]
    public void Domain_Bar_invariants_accept_valid_ohlcv()
    {
        var bar = new Bar
        {
            InstrumentId = new InstrumentId("TX-202612"),
            BarType = new BarType("1m"),
            Open = new Price(100m),
            High = new Price(105m),
            Low = new Price(99m),
            Close = new Price(103m),
            Volume = new Quantity(1200m),
            StartTimestamp = new UtcNanoseconds(1),
            EndTimestamp = new UtcNanoseconds(2),
            IsClosed = true,
            Source = "catalog",
        };

        BarInvariants.Validate(bar);
    }

    [Fact]
    public void Domain_Bar_invariants_reject_invalid_high()
    {
        var bar = new Bar
        {
            InstrumentId = new InstrumentId("TX-202612"),
            BarType = new BarType("1m"),
            Open = new Price(100m),
            High = new Price(98m),
            Low = new Price(97m),
            Close = new Price(99m),
            Volume = new Quantity(10m),
            StartTimestamp = new UtcNanoseconds(1),
            EndTimestamp = new UtcNanoseconds(2),
            IsClosed = true,
            Source = "catalog",
        };

        Assert.Throws<ArgumentException>(() => BarInvariants.Validate(bar));
    }

    [Fact]
    public void Domain_OrderRequest_limit_requires_limit_price()
    {
        var request = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(1),
            StrategyId = new StrategyId("demo"),
            ClientOrderId = new ClientOrderId("c1"),
        };

        Assert.Throws<ArgumentException>(() => OrderRequestValidation.ValidateShape(request));
    }

    [Fact]
    public void Domain_InstrumentPriceRules_tick_alignment()
    {
        var tick = new Price(0.5m);
        Assert.True(InstrumentPriceRules.IsOnTick(new Price(100.5m), tick));
        Assert.False(InstrumentPriceRules.IsOnTick(new Price(100.1m), tick));
        Assert.Equal(100.5m, InstrumentPriceRules.RoundToTick(new Price(100.26m), tick).Value);
    }
}