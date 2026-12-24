using QuantTrading.Charts;
using QuantTrading.Domain;

namespace QuantTrading.Charts.Tests;

public sealed class ChartTradingBrokerMergeTests
{
    [Fact]
    public void REQ011_ChartTradingBrokerMerge_MergesExternalWorkingOrders()
    {
        var local = new[]
        {
            new ChartOrderRowDto("local-1", "c1", "TX-202701", "TAIFEX", "BUY", "LIMIT", "Working", 1m, 21000m),
        };
        var broker = new[]
        {
            new BrokerWorkingOrderSnapshot(
                "brk-9",
                new ClientOrderId("ext1"),
                new InstrumentId("TX-202612"),
                OrderSide.Sell,
                "LIMIT",
                2m,
                21100m,
                "Working",
                10),
        };

        var merged = ChartTradingBrokerMerge.MergeOrders(local, broker, "TAIFEX");

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, o => o.Id == "ext1");
    }

    [Fact]
    public void REQ011_ChartTradingBrokerMerge_UsesFillPrice_NotLimit()
    {
        var fill = new Fill
        {
            FillId = new FillId("f1"),
            OrderId = new OrderId("o1"),
            InstrumentId = new InstrumentId("TX-202701"),
            Side = OrderSide.Buy,
            Quantity = new Quantity(1),
            Price = new Price(20999m),
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };

        var row = ChartOrderMapper.ToChartFillRow(fill, "TAIFEX");

        Assert.Equal(20999m, row.Price);
    }
}