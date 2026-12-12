namespace QuantTrading.Portfolio.Tests;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Portfolio;

public sealed class PortfolioEngineTests
{
    private static readonly AccountId Account = new("acc1");
    private static readonly InstrumentId Instrument = new("TX-202612");

    [Fact]
    public void REQ003_AC01_Fifo_realized_pnl_on_partial_close()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, contractMultiplier: 200);
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 2, 20000));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Sell, 1, 20010));

        var position = cache.GetPosition(Account, Instrument);
        Assert.NotNull(position);
        Assert.Equal(1, position.Quantity.Value);
        Assert.Equal(2000, position.RealizedPnL.Value);
        Assert.Equal(20000, position.AverageEntryPrice.Value);
    }

    [Fact]
    public void REQ003_AC02_Fifo_layers_two_buys_then_partial_sell()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, contractMultiplier: 200);
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20000));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20020));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Sell, 1, 20030));

        var position = cache.GetPosition(Account, Instrument);
        Assert.NotNull(position);
        Assert.Equal(1, position.Quantity.Value);
        Assert.Equal(6000, position.RealizedPnL.Value);
        Assert.Equal(20020, position.AverageEntryPrice.Value);
    }

    [Fact]
    public void REQ003_AC03_Sell_more_than_long_flips_to_short_two_lots()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, contractMultiplier: 200);
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20000));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Sell, 3, 19990));

        var position = cache.GetPosition(Account, Instrument);
        Assert.NotNull(position);
        Assert.Equal(PositionSide.Short, position.Side);
        Assert.Equal(2, position.Quantity.Value);
        Assert.Equal(-2000, position.RealizedPnL.Value);
        Assert.Equal(19990, position.AverageEntryPrice.Value);
    }

    [Fact]
    public void REQ006_AC03_roll_close_and_reopen_realized_and_new_cost()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, contractMultiplier: 200);
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20000));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Sell, 1, 20100));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20050));

        var position = cache.GetPosition(Account, Instrument);
        Assert.NotNull(position);
        Assert.Equal(1, position.Quantity.Value);
        Assert.Equal(20_000, position.RealizedPnL.Value);
        Assert.Equal(20_050, position.AverageEntryPrice.Value);
    }

    [Fact]
    public void REQ003_AC04_Unrealized_pnl_uses_multiplier()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, contractMultiplier: 200);
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Buy, 1, 20000));
        portfolio.ApplyFill(Account, CreateFill(OrderSide.Sell, 3, 19990));

        portfolio.MarkUnrealized(Account, Instrument, new Price(19980));
        var position = cache.GetPosition(Account, Instrument);
        Assert.NotNull(position);
        Assert.Equal(4000, position.UnrealizedPnL.Value);
    }

    private static Fill CreateFill(OrderSide side, decimal quantity, decimal price) =>
        new()
        {
            FillId = new FillId(Guid.NewGuid().ToString("N")),
            OrderId = new OrderId("o1"),
            InstrumentId = Instrument,
            Price = new Price(price),
            Quantity = new Quantity(quantity),
            Side = side,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        };
}