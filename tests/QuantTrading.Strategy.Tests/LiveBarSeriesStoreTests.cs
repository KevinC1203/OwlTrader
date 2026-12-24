namespace QuantTrading.Strategy.Tests;

using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy.Live;

public sealed class LiveBarSeriesStoreTests
{
    [Fact]
    public void REQ_LiveBarSeriesStore_DeduplicatesSameStartTimestamp()
    {
        var store = new LiveBarSeriesStore();
        var bar = SampleBar(1000, 100);
        store.SeedHistory([bar]);
        Assert.Equal(1, store.ClosedCount);
        store.TryApplyTickBar(bar with { Close = new Price(101), IsClosed = true }, out _, out var closed);
        Assert.True(closed);
        Assert.Equal(1, store.ClosedCount);
        Assert.Equal(101m, store.SnapshotForStrategy()[0].Close.Value);
    }

    private static Bar SampleBar(long startNs, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
}