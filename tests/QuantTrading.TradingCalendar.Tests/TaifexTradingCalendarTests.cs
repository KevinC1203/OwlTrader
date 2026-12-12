using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexTradingCalendarTests
{
    private static TaifexTradingCalendar CreateCalendar()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "docs",
            "config",
            "trading-calendar.taifex.json");
        path = Path.GetFullPath(path);
        return TaifexTradingCalendar.LoadFromFile(path);
    }

    private static long TaipeiInstantNs(int year, int month, int day, int hour, int minute)
    {
        var offset = new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(8));
        return offset.ToUnixTimeMilliseconds() * 1_000_000L;
    }

    [Fact]
    public void REQ001_AC04_FridayNightMapsToMondayTradingDate()
    {
        var calendar = CreateCalendar();
        var ns = TaipeiInstantNs(2026, 12, 11, 20, 0);

        var ok = calendar.TryResolveSession(ns, out var tradingDate, out var marketType);

        Assert.True(ok);
        Assert.Equal(new DateOnly(2026, 12, 14), tradingDate);
        Assert.Equal(TradingMarketType.FutureNight, marketType);
    }

    [Fact]
    public void REQ001_DaySessionUsesSameTradingDate()
    {
        var calendar = CreateCalendar();
        var ns = TaipeiInstantNs(2026, 12, 14, 9, 0);

        var ok = calendar.TryResolveSession(ns, out var tradingDate, out var marketType);

        Assert.True(ok);
        Assert.Equal(new DateOnly(2026, 12, 14), tradingDate);
        Assert.Equal(TradingMarketType.FutureDay, marketType);
    }

    [Fact]
    public void ADR009_HolidayIsNotTradingDay()
    {
        var calendar = CreateCalendar();
        Assert.False(calendar.IsTradingDay(new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void REQ006_CountsTradingDaysBetweenExcludesWeekends()
    {
        var calendar = CreateCalendar();
        var from = new DateOnly(2026, 12, 11);
        var to = new DateOnly(2026, 12, 16);
        var count = calendar.CountTradingDaysBetween(from, to);
        Assert.Equal(3, count);
    }
}