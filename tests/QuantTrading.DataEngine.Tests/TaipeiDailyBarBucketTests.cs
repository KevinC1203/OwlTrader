namespace QuantTrading.DataEngine.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class TaipeiDailyBarBucketTests
{
    [Fact]
    public void REQ_Taifex1dBar_EndsAt1345OnTradingDay()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var tradingDay = new DateOnly(2026, 12, 2);
        var dayOpen = tradingDay.ToDateTime(new TimeOnly(8, 45));
        var eventNs = TaipeiLocalToNs(dayOpen);
        Assert.True(
            TaipeiBarBucketMath.TryResolveBucketStartNs(
                eventNs,
                24 * 60,
                "all",
                holidays,
                out _,
                out var bucketEndNs));
        var endLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTimeOffset.FromUnixTimeMilliseconds(bucketEndNs / 1_000_000L).UtcDateTime,
            TaipeiZone());
        Assert.Equal(new DateOnly(2026, 12, 2), DateOnly.FromDateTime(endLocal));
        Assert.Equal(13, endLocal.Hour);
        Assert.Equal(45, endLocal.Minute);
    }

    [Fact]
    public void REQ_Taifex1dBar_DoesNotFlushAt0500NightEnd()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var aggregator = new TaipeiSessionBarAggregator(BarAggregation.OneDay, 24 * 60, "all", holidaysForDaily: holidays);
        var tradingDay = new DateOnly(2026, 12, 2);
        var nightTick = TaipeiLocalToNs(tradingDay.AddDays(-1).ToDateTime(new TimeOnly(22, 0)));
        aggregator.OnTrade(CreateTrade(nightTick, 100m));
        var fiveAm = TaipeiLocalToNs(tradingDay.ToDateTime(new TimeOnly(5, 0)));
        var flushed = aggregator.FlushIfSessionEnded(fiveAm);
        Assert.Empty(flushed);
        var afterClose = TaipeiLocalToNs(tradingDay.ToDateTime(new TimeOnly(13, 46)));
        flushed = aggregator.FlushIfSessionEnded(afterClose);
        Assert.Single(flushed);
    }

    private static TradeTick CreateTrade(long eventNs, decimal price) =>
        new()
        {
            InstrumentId = new InstrumentId("TX"),
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
        };

    private static long TaipeiLocalToNs(DateTime taipeiUnspecified)
    {
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(taipeiUnspecified, DateTimeKind.Unspecified), TaipeiZone());
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
    }

    private static TimeZoneInfo TaipeiZone() =>
        TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    private static string HolidaysPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "docs", "config", "taifex-holidays-2026.json");
    }
}