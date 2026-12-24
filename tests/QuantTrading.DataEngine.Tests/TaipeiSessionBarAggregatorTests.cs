namespace QuantTrading.DataEngine.Tests;

using QuantTrading.Domain;

public sealed class TaipeiSessionBarAggregatorTests
{
    private static readonly InstrumentId Instrument = new("TX");
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    [Theory]
    [InlineData("1m", 1)]
    [InlineData("5m", 5)]
    [InlineData("15m", 15)]
    public void REQ_LiveBarAgg_EmitsBarUpdatedThenBarClosed(string interval, int minutes)
    {
        if (!BarAggregation.TryParseInterval(interval, out var barType, out _))
        {
            throw new InvalidOperationException();
        }

        var aggregator = new TaipeiSessionBarAggregator(barType, minutes, "regular");
        var day = new DateOnly(2026, 6, 2);
        var t0 = TaipeiLocalToUtcNs(day, 8, 45);
        var first = aggregator.OnTrade(CreateTrade(t0, 100m));
        Assert.Single(first);
        Assert.False(first[0].IsClosed);

        var t1 = aggregator.OnTrade(CreateTrade(t0 + 30_000_000_000L, 101m));
        Assert.Single(t1);
        Assert.False(t1[0].IsClosed);
        Assert.Equal(101m, t1[0].Close.Value);

        var bucketNs = minutes * BarAggregation.NanosecondsPerMinute;
        var nextBucket = aggregator.OnTrade(CreateTrade(t0 + bucketNs, 102m));
        Assert.Equal(2, nextBucket.Count);
        Assert.True(nextBucket[0].IsClosed);
        Assert.False(nextBucket[1].IsClosed);
    }

    [Fact]
    public void REQ_LiveBarAgg_RegularSession_IgnoresAfterHoursTick()
    {
        var aggregator = new TaipeiSessionBarAggregator(BarAggregation.OneMinute, 1, "regular");
        var day = new DateOnly(2026, 6, 2);
        var night = TaipeiLocalToUtcNs(day, 20, 0);
        var bars = aggregator.OnTrade(CreateTrade(night, 100m));
        Assert.Empty(bars);
    }

    private static TradeTick CreateTrade(long eventNs, decimal price) =>
        new()
        {
            InstrumentId = Instrument,
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
        };

    private static long TaipeiLocalToUtcNs(DateOnly day, int hour, int minute)
    {
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Taipei);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
    }
}