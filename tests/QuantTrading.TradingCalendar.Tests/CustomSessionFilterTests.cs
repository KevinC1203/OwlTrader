namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class CustomSessionFilterTests
{
    [Fact]
    public void REQ_SymbolSettings_AC01_TaifexDualSession_FiltersGapMinutes()
    {
        var sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

        Assert.True(Within(sessions, tz, 2026, 6, 2, 9, 0));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 13, 44));
        Assert.False(Within(sessions, tz, 2026, 6, 2, 13, 46));
        Assert.False(Within(sessions, tz, 2026, 6, 2, 8, 44));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 15, 30));
        Assert.True(Within(sessions, tz, 2026, 6, 3, 4, 30));
        Assert.False(Within(sessions, tz, 2026, 6, 3, 5, 1));
    }

    [Fact]
    public void REQ_SymbolSettings_AC02_SessionEnd_DaySessionAnchorsTradingDate()
    {
        var sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var utc = new DateTimeOffset(2026, 6, 2, 1, 30, 0, TimeSpan.Zero);
        var tradingDate = CustomSessionFilter.GetTradingDate(utc, sessions, tz.Id, holidays: null);
        Assert.Equal(new DateOnly(2026, 6, 2), tradingDate);
    }

    private static bool Within(
        IReadOnlyList<TradingSessionRule> sessions,
        TimeZoneInfo tz,
        int y,
        int m,
        int d,
        int hour,
        int minute)
    {
        var local = new DateTimeOffset(y, m, d, hour, minute, 0, tz.GetUtcOffset(new DateTime(y, m, d, hour, minute, 0)));
        var utc = local.ToUniversalTime();
        return CustomSessionFilter.IsWithinAnySession(utc, sessions, tz.Id);
    }
}