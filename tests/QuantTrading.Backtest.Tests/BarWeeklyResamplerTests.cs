namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.Domain;

public sealed class BarWeeklyResamplerTests
{
    [Fact]
    public void REQ_Wave1_Weekly_AggregatesDailyBarsByIsoWeek()
    {
        var instrument = new InstrumentId("TX");
        var daily = new List<Bar>
        {
            Daily(instrument, new DateOnly(2026, 12, 1), 100m, 110m, 95m, 105m, 10m),
            Daily(instrument, new DateOnly(2026, 12, 2), 105m, 115m, 100m, 112m, 20m),
            Daily(instrument, new DateOnly(2026, 12, 8), 112m, 118m, 108m, 116m, 5m),
        };

        var weekly = BarWeeklyResampler.Aggregate(daily);

        Assert.Equal(2, weekly.Count);
        Assert.Equal(115m, weekly[0].High.Value);
        Assert.Equal(95m, weekly[0].Low.Value);
        Assert.Equal(112m, weekly[0].Close.Value);
        Assert.Equal(30m, weekly[0].Volume.Value);
        Assert.Equal("1w", weekly[0].BarType.Value);
    }

    private static Bar Daily(InstrumentId id, DateOnly day, decimal o, decimal h, decimal l, decimal c, decimal vol)
    {
        var taipei = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), taipei);
        var startNs = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        return new Bar
        {
            InstrumentId = id,
            BarType = BarAggregation.OneDay,
            Open = new Price(o),
            High = new Price(h),
            Low = new Price(l),
            Close = new Price(c),
            Volume = new Quantity(vol),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 86_400_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
    }
}