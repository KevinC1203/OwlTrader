namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Domain;

public sealed class BarResamplerSessionCloseTests
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    [Theory]
    [InlineData(5, 13, 40)]
    [InlineData(15, 13, 30)]
    [InlineData(30, 13, 15)]
    [InlineData(60, 12, 45)]
    public void REQ_SymbolSettings_AC21_Resample_Includes1345CloseInFinalDayBucket(
        int intervalMinutes,
        int expectedLastHour,
        int expectedLastMinute)
    {
        var oneMinute = BuildDaySessionThroughClose();
        var resampled = BarResampler.Resample(oneMinute, intervalMinutes, "regular");
        var last = resampled.OrderBy(b => b.StartTimestamp.Value).Last();
        var startLocal = ToTaipei(last.StartTimestamp.Value);
        Assert.Equal(expectedLastHour, startLocal.Hour);
        Assert.Equal(expectedLastMinute, startLocal.Minute);
        Assert.Equal(new Price(13_635m), last.Close);
        Assert.Equal(new Price(13_650m), last.High);
    }

    [Theory]
    [InlineData(5, 4, 55)]
    [InlineData(15, 4, 45)]
    [InlineData(30, 4, 30)]
    [InlineData(60, 4, 0)]
    public void REQ_SymbolSettings_AC22_Resample_Includes0500CloseInFinalNightBucket(
        int intervalMinutes,
        int expectedLastHour,
        int expectedLastMinute)
    {
        var oneMinute = BuildNightSessionThroughClose();
        var resampled = BarResampler.Resample(oneMinute, intervalMinutes, "afterhours");
        var last = resampled.OrderBy(b => b.StartTimestamp.Value).Last();
        var startLocal = ToTaipei(last.StartTimestamp.Value);
        Assert.Equal(expectedLastHour, startLocal.Hour);
        Assert.Equal(expectedLastMinute, startLocal.Minute);
        Assert.Equal(new Price(21_205m), last.Close);
    }

    private static List<Bar> BuildDaySessionThroughClose()
    {
        var bars = new List<Bar>();
        for (var minute = 8 * 60 + 45; minute <= 13 * 60 + 44; minute++)
        {
            bars.Add(MinuteBar(2026, 6, 2, minute / 60, minute % 60, close: 13_630m));
        }

        bars.Add(MinuteBar(2026, 6, 2, 13, 45, close: 13_635m, high: 13_650m));
        return bars;
    }

    private static List<Bar> BuildNightSessionThroughClose()
    {
        var bars = new List<Bar>();
        for (var minute = 4 * 60 + 45; minute <= 4 * 60 + 59; minute++)
        {
            bars.Add(MinuteBar(2026, 6, 3, minute / 60, minute % 60, close: 21_200m));
        }

        bars.Add(MinuteBar(2026, 6, 3, 5, 0, close: 21_205m, high: 21_210m));
        return bars;
    }

    private static Bar MinuteBar(
        int y,
        int m,
        int d,
        int hour,
        int minute,
        decimal close,
        decimal? high = null)
    {
        var local = new DateTimeOffset(y, m, d, hour, minute, 0, Taipei.GetUtcOffset(new DateTime(y, m, d, hour, minute, 0)));
        var startNs = local.ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L;
        var px = close;
        return new Bar
        {
            InstrumentId = new InstrumentId("TXFA6"),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
            Open = new Price(px),
            High = new Price(high ?? px),
            Low = new Price(px - 1m),
            Close = new Price(px),
            Volume = new Quantity(1m),
            IsClosed = true,
            Source = "test",
        };
    }

    private static DateTime ToTaipei(long startNs)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(startNs / 1_000_000L).UtcDateTime;
        return TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
    }
}