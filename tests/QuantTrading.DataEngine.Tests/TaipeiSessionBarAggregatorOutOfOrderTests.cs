namespace QuantTrading.DataEngine.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class TaipeiSessionBarAggregatorOutOfOrderTests
{
    private static readonly InstrumentId Instrument = new("TX");

    [Fact]
    public void REQ_LiveBarAgg_DropsLateTickOlderThanFormingBucket()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var aggregator = new TaipeiSessionBarAggregator(BarAggregation.OneMinute, 1, "regular");
        var day = new DateOnly(2026, 6, 2);
        var t0 = TaipeiNs(day, 8, 45);
        var t1 = TaipeiNs(day, 8, 46);
        aggregator.OnTrade(CreateTrade(t1, 102m));
        var late = aggregator.OnTrade(CreateTrade(t0, 100m));
        Assert.Empty(late);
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

    private static long TaipeiNs(DateOnly day, int hour, int minute)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
    }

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