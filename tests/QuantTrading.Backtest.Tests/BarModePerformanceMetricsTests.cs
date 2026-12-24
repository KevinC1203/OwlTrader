namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.Optimization;
using QuantTrading.Domain;

public sealed class BarModePerformanceMetricsTests
{
    [Fact]
    public void REQ_Optimizer_MaxDrawdown_ScalesWithPointValueTwd()
    {
        var fills = new List<Fill>
        {
            MakeFill(OrderSide.Buy, 100m, 1, commission: 0m),
            MakeFill(OrderSide.Sell, 90m, 1, commission: 0m),
        };

        var dd1 = BarModePerformanceAnalyzer.ComputeMaxDrawdown(
            fills, 1_000_000m, pointValueTwd: 1m, slippagePerUnit: 0m, data1: []);
        var dd200 = BarModePerformanceAnalyzer.ComputeMaxDrawdown(
            fills, 1_000_000m, pointValueTwd: 200m, slippagePerUnit: 0m, data1: []);

        Assert.True(dd200 > dd1);
        Assert.InRange(dd200 / dd1, 199m, 201m);
    }

    private static Fill MakeFill(OrderSide side, decimal price, int qty, decimal commission) =>
        new()
        {
            FillId = new FillId($"f-{side}-{price}"),
            OrderId = new OrderId("o-1"),
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(price),
            Quantity = new Quantity(qty),
            Side = side,
            Commission = new Money(commission),
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        };
}