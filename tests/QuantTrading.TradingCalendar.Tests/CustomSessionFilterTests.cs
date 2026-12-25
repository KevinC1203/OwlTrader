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

        Assert.True(Within(sessions, tz, 2026, 6, 2, 8, 45));
        Assert.False(Within(sessions, tz, 2026, 6, 2, 8, 44));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 9, 0));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 13, 44));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 13, 45));
        Assert.False(Within(sessions, tz, 2026, 6, 2, 13, 46));
        Assert.False(Within(sessions, tz, 2026, 6, 2, 14, 59));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 15, 0));
        Assert.True(Within(sessions, tz, 2026, 6, 2, 15, 30));
        Assert.True(Within(sessions, tz, 2026, 6, 3, 4, 30));
        Assert.True(Within(sessions, tz, 2026, 6, 3, 5, 0));
        Assert.False(Within(sessions, tz, 2026, 6, 3, 5, 1));
    }

    [Fact]
    public void REQ_SymbolSettings_AC03_SessionCloseBoundaryBars_RetainedInFilterBars()
    {
        var sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var bars = new[]
        {
            BarAt(tz, 2026, 6, 2, 13, 44),
            BarAt(tz, 2026, 6, 2, 13, 45),
            BarAt(tz, 2026, 6, 2, 13, 46),
            BarAt(tz, 2026, 6, 3, 5, 0),
            BarAt(tz, 2026, 6, 3, 5, 1),
        };

        var filtered = CustomSessionFilter.FilterBars(bars, sessions, tz.Id);
        var minutes = filtered
            .Select(b =>
            {
                var utc = DateTimeOffset.FromUnixTimeSeconds(b.StartTimestamp.Value / 1_000_000_000L);
                var local = TimeZoneInfo.ConvertTime(utc, tz);
                return (local.Month, local.Day, local.Hour, local.Minute);
            })
            .ToHashSet();

        Assert.Contains((6, 2, 13, 44), minutes);
        Assert.Contains((6, 2, 13, 45), minutes);
        Assert.DoesNotContain((6, 2, 13, 46), minutes);
        Assert.Contains((6, 3, 5, 0), minutes);
        Assert.DoesNotContain((6, 3, 5, 1), minutes);
    }

    [Fact]
    public void REQ_SymbolSettings_AC04_NightSessionClose_AnchorsTradingDate()
    {
        var sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = new DateTimeOffset(2026, 6, 3, 5, 0, 0, tz.GetUtcOffset(new DateTime(2026, 6, 3, 5, 0, 0)));
        var tradingDate = CustomSessionFilter.GetTradingDate(local.ToUniversalTime(), sessions, tz.Id, holidays: null);
        Assert.Equal(new DateOnly(2026, 6, 2), tradingDate);
    }

    [Fact]
    public void REQ_SymbolSettings_AC24_TuesdayNightClose_UsesNextTradingDayWithHolidayCalendar()
    {
        var sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var holidays = TaifexHolidayCalendar.LoadFromFile(RepoPath("docs", "config", "taifex-holidays-2026.json"));
        var local = new DateTimeOffset(2026, 6, 2, 5, 0, 0, tz.GetUtcOffset(new DateTime(2026, 6, 2, 5, 0, 0)));
        var tradingDate = CustomSessionFilter.GetTradingDate(local.ToUniversalTime(), sessions, tz.Id, holidays);
        Assert.Equal(new DateOnly(2026, 6, 2), tradingDate);
    }

    private static string RepoPath(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return Path.Combine([dir.FullName, .. parts]);
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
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

    private static Bar BarAt(TimeZoneInfo tz, int y, int m, int d, int hour, int minute)
    {
        var local = new DateTimeOffset(y, m, d, hour, minute, 0, tz.GetUtcOffset(new DateTime(y, m, d, hour, minute, 0)));
        var startNs = local.ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L;
        var endNs = startNs + 60_000_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(endNs),
            Open = new Price(1m),
            High = new Price(1m),
            Low = new Price(1m),
            Close = new Price(1m),
            Volume = new Quantity(1m),
            IsClosed = true,
            Source = "test",
        };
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