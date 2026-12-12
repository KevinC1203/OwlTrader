namespace QuantTrading.DataEngine.Tests;

using QuantTrading.DataEngine;
using QuantTrading.Domain;

public sealed class BarAggregatorTests
{
    private static readonly InstrumentId Instrument = new("TX-202612");

    [Fact]
    public void REQ001_AC01_One_minute_bar_aggregates_trades_in_same_minute()
    {
        var minute = 1_700_000_000_000_000_000L;
        minute = BarAggregation.FloorToMinute(minute);
        var aggregator = new OneMinuteBarAggregator();

        aggregator.OnTrade(CreateTrade(minute, 100, 1));
        var secondPass = aggregator.OnTrade(CreateTrade(minute + 59_000_000_000L, 102, 2));

        var last = secondPass[^1];
        Assert.False(last.IsClosed);
        Assert.Equal(100, last.Open.Value);
        Assert.Equal(102, last.High.Value);
        Assert.Equal(100, last.Low.Value);
        Assert.Equal(102, last.Close.Value);
        Assert.Equal(3, last.Volume.Value);
        Assert.Equal(minute, last.StartTimestamp.Value);
    }

    [Fact]
    public void REQ001_AC02_Trade_on_next_minute_starts_new_bar()
    {
        var minute = BarAggregation.FloorToMinute(1_700_000_060_000_000_000L);
        var aggregator = new OneMinuteBarAggregator();
        aggregator.OnTrade(CreateTrade(minute, 100, 1));
        var next = aggregator.OnTrade(CreateTrade(minute + BarAggregation.NanosecondsPerMinute, 101, 1));

        Assert.Equal(2, next.Count);
        Assert.True(next[0].IsClosed);
        Assert.Equal(minute + BarAggregation.NanosecondsPerMinute, next[1].StartTimestamp.Value);
    }

    [Fact]
    public void REQ001_AC03_Trial_trade_does_not_change_bar()
    {
        var minute = BarAggregation.FloorToMinute(1_700_000_000_000_000_000L);
        var aggregator = new OneMinuteBarAggregator();
        aggregator.OnTrade(CreateTrade(minute, 100, 1));
        var trial = aggregator.OnTrade(CreateTrade(minute + 1, 999, 1, isTrial: true));
        Assert.Empty(trial);
        var closed = aggregator.FlushForming();
        Assert.NotNull(closed);
        Assert.Equal(100, closed!.Close.Value);
    }

    private static TradeTick CreateTrade(long eventNs, decimal price, decimal qty, bool isTrial = false) =>
        new()
        {
            InstrumentId = Instrument,
            Price = new Price(price),
            Quantity = new Quantity(qty),
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
            IsTrial = isTrial,
        };
}