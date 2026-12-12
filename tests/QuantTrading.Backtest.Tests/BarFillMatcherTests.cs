namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest;
using QuantTrading.Domain;

public sealed class BarFillMatcherTests
{
    private static readonly InstrumentId Tx = new("TX");
    private static readonly BarType OneMinute = new("1m");

    [Fact]
    public void Req005_Ac01_LimitTouchLowDoesNotFill()
    {
        var order = BuyLimit(20_000, OrderStatus.Accepted);
        var bar = Bar(open: 20_010, high: 20_010, low: 20_000, close: 20_005);

        var matched = BarFillMatcher.TryMatch(order, bar, new BacktestFillOptions(), out var price);

        Assert.False(matched);
        Assert.Equal(0, price);
    }

    [Fact]
    public void Req005_Ac02_LimitPenetratesLowFillsAtLimit()
    {
        var order = BuyLimit(20_000, OrderStatus.Accepted);
        var bar = Bar(open: 20_010, high: 20_010, low: 19_999, close: 20_000);

        var matched = BarFillMatcher.TryMatch(order, bar, new BacktestFillOptions(), out var price);

        Assert.True(matched);
        Assert.Equal(20_000, price);
    }

    [Fact]
    public void Req005_Ac03_LimitBetterOpenFillsAtOpen()
    {
        var order = BuyLimit(20_000, OrderStatus.Accepted);
        var bar = Bar(open: 19_990, high: 20_000, low: 19_990, close: 19_995);

        var matched = BarFillMatcher.TryMatch(order, bar, new BacktestFillOptions(), out var price);

        Assert.True(matched);
        Assert.Equal(19_990, price);
    }

    [Fact]
    public void Req005_Ac04_MarketFillsAtOpenPlusSlippage()
    {
        var order = BuyLimit(0, OrderStatus.Accepted) with { OrderType = OrderType.Market, LimitPrice = null };
        var bar = Bar(open: 20_005, high: 20_010, low: 20_000, close: 20_008);
        var options = new BacktestFillOptions { SlippagePoints = 1 };

        var matched = BarFillMatcher.TryMatch(order, bar, options, out var price);

        Assert.True(matched);
        Assert.Equal(20_006, price);
    }

    private static Order BuyLimit(decimal limit, OrderStatus status) =>
        new()
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = Tx,
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(1),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(1),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = limit == 0 ? null : new Price(limit),
            TimeInForce = TimeInForce.Day,
            Status = status,
            StrategyId = new StrategyId("test"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        };

    private static Bar Bar(decimal open, decimal high, decimal low, decimal close) =>
        new()
        {
            InstrumentId = Tx,
            BarType = OneMinute,
            Open = new Price(open),
            High = new Price(high),
            Low = new Price(low),
            Close = new Price(close),
            Volume = new Quantity(100),
            StartTimestamp = new UtcNanoseconds(1_000),
            EndTimestamp = new UtcNanoseconds(2_000),
            IsClosed = true,
            Source = "test",
        };
}