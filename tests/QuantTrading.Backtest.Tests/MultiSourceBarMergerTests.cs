namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.Domain;

public sealed class MultiSourceBarMergerTests
{
    [Fact]
    public void REQ_SourceMapping_AC05_MergeByPriority_DeduplicatesTimestampsHigherPriorityWins()
    {
        var primary = new[]
        {
            BarAt("MTX", 100, 10m),
            BarAt("MTX", 200, 11m),
        };
        var secondary = new[]
        {
            BarAt("MXF", 100, 99m),
            BarAt("MXF", 300, 12m),
        };

        var merged = MultiSourceBarMerger.Merge(
            [primary, secondary],
            SymbolDataMergeMode.MergeByPriority,
            "MTX");

        Assert.Equal(3, merged.Count);
        Assert.Equal(10m, merged[0].Close.Value);
        Assert.Equal(11m, merged[1].Close.Value);
        Assert.Equal(12m, merged[2].Close.Value);
        Assert.All(merged, b => Assert.Equal("MTX", b.InstrumentId.Value));
    }

    private static Bar BarAt(string instrument, long ts, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId(instrument),
            BarType = BarAggregation.OneMinute,
            EndTimestamp = new UtcNanoseconds(ts),
            StartTimestamp = new UtcNanoseconds(ts - 1),
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = "test",
        };
}