namespace QuantTrading.TradingCalendar.Tests;

public sealed class TaifexExchangeTradingDayTests
{
    [Fact]
    public void REQ_TaifexTradingDay_1505Taipei_IsNextTradingDay()
    {
        var holidays = TaifexHolidayCalendar.LoadFromFile(HolidaysPath());
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = new DateTime(2026, 6, 5, 15, 5, 0, DateTimeKind.Unspecified);
        var tradingDay = TaifexExchangeTradingDay.FromTaipeiLocal(local, holidays);
        Assert.Equal(new DateOnly(2026, 6, 8), tradingDay);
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