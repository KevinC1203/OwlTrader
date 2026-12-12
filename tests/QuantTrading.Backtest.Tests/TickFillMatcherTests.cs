namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest;
using QuantTrading.Domain;

public sealed class TickFillMatcherTests
{
    private static readonly UtcNanoseconds Now = new(1);

    [Fact]
    public void TickFillMatcher_limit_buy_does_not_fill_above_limit()
    {
        var order = LimitBuy(20_000);
        var trade = Trade(20_010);
        var matched = TickFillMatcher.TryMatch(order, trade, new BacktestFillOptions(), out _);
        Assert.False(matched);
    }

    [Fact]
    public void TickFillMatcher_limit_buy_fills_at_trade_when_below_limit()
    {
        var order = LimitBuy(20_000);
        var trade = Trade(19_999);
        var matched = TickFillMatcher.TryMatch(order, trade, new BacktestFillOptions(), out var price);
        Assert.True(matched);
        Assert.Equal(19_999m, price);
    }

    [Fact]
    public void TickFillMatcher_limit_buy_fills_at_limit_when_equal()
    {
        var order = LimitBuy(20_000);
        var trade = Trade(20_000);
        var matched = TickFillMatcher.TryMatch(order, trade, new BacktestFillOptions(), out var price);
        Assert.True(matched);
        Assert.Equal(20_000m, price);
    }

    [Fact]
    public void TickFillMatcher_market_buy_applies_slippage()
    {
        var order = MarketBuy();
        var options = new BacktestFillOptions { SlippagePoints = 1 };
        var trade = Trade(20_005);
        var matched = TickFillMatcher.TryMatch(order, trade, options, out var price);
        Assert.True(matched);
        Assert.Equal(20_006m, price);
    }

    private static Order LimitBuy(decimal limit) =>
        new()
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX"),
            StrategyId = new StrategyId("s"),
            AccountId = new AccountId("a"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Accepted,
            OriginalQuantity = new Quantity(1),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(1),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(limit),
            CreatedTimestamp = Now,
            UpdatedTimestamp = Now,
        };

    private static Order MarketBuy() =>
        new()
        {
            OrderId = new OrderId("o2"),
            ClientOrderId = new ClientOrderId("c2"),
            InstrumentId = new InstrumentId("TX"),
            StrategyId = new StrategyId("s"),
            AccountId = new AccountId("a"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Market,
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Accepted,
            OriginalQuantity = new Quantity(1),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(1),
            ClosedQuantity = Quantity.Zero,
            CreatedTimestamp = Now,
            UpdatedTimestamp = Now,
        };

    private static TradeTick Trade(decimal price) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = Now,
            ReceiveTimestamp = new UtcNanoseconds(2),
        };
}