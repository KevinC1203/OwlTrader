using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexTradingCalendarTests
{
  private static readonly ProductSessionSchedule TxSchedule =
      ProductSessionSchedule.FromTaifexStrings(["08:45", "13:45"], ["15:00", "05:00"]);

    [Fact]
    public void REQ001_AC04_FridayNightTrade_maps_to_next_monday_trading_date()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(RepoPath("docs", "config", "taifex-holidays-2026.json"));
        var calendar = new TaifexTradingCalendar(holidays);

        // 2024-01-05 is Friday; 2024-01-08 is Monday (winter, no DST).
        var fridayNightUtc = TaipeLocalToUtc(new DateTime(2024, 1, 5, 20, 0, 0));
        var tradingDate = calendar.GetTradingDate(fridayNightUtc);

        Assert.Equal(new DateOnly(2024, 1, 8), tradingDate);
        Assert.Equal(TradingSessionKind.Night, calendar.GetSessionKind(fridayNightUtc, TxSchedule));
    }

    [Fact]
    public void SessionEndPlanner_returns_day_and_night_boundaries()
    {
        var schedule = ProductSessionSchedule.FromTaifexStrings(["08:45", "13:45"], ["15:00", "05:00"]);
        var ends = TaifexSessionEndPlanner.GetSessionEndTimes(new DateOnly(2024, 1, 2), schedule);
        Assert.Equal(2, ends.Count);
        Assert.True(ends[0].Value < ends[1].Value);
    }

    [Fact]
    public void InstrumentConfigValidator_requires_broker_symbols_for_live()
    {
        var path = RepoPath("docs", "config", "instruments.taifex.json");
        var result = TaifexInstrumentConfigValidator.ValidateFile(path, requireVerifiedForLive: true);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("brokerSymbols", StringComparison.OrdinalIgnoreCase));
    }

    private static string RepoPath(params string[] parts)
    {
        var segments = new List<string> { AppContext.BaseDirectory, "..", "..", "..", "..", ".." };
        segments.AddRange(parts);
        return Path.GetFullPath(Path.Combine(segments.ToArray()));
    }

    private static UtcNanoseconds TaipeLocalToUtc(DateTime localTaipei)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var unspecified = DateTime.SpecifyKind(localTaipei, DateTimeKind.Unspecified);
        var offset = new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified));
        return new UtcNanoseconds(offset.ToUnixTimeMilliseconds() * 1_000_000L);
    }
}