namespace QuantTrading.TradingCalendar.Tests;

using QuantTrading.TradingCalendar;

public sealed class TaifexHolidayDirectoryTests
{
    [Fact]
    public void REQ_Wave2_AC10_LoadFromDirectory_Merges2026And2027()
    {
        var root = RepoPath("docs", "config");
        var calendar = TaifexHolidayCalendar.LoadFromDirectory(root);
        Assert.True(calendar.IsHoliday(new DateOnly(2026, 2, 16)));
        Assert.True(calendar.IsHoliday(new DateOnly(2027, 6, 9)));
        Assert.False(calendar.IsHoliday(new DateOnly(2026, 3, 2)));
        Assert.False(calendar.IsHoliday(new DateOnly(2026, 1, 2)));
        Assert.Equal(18, calendar.EnumerateHolidays().Count(d => d.Year == 2026));
    }

  private static string RepoPath(params string[] segments) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", Path.Combine(segments)));
}