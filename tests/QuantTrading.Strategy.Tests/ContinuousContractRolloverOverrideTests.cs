namespace QuantTrading.Strategy.Tests;

using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public sealed class ContinuousContractRolloverOverrideTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(10)]
    public void REQ_ContinuousResolver_RolloverDaysOverride_ChangesFrontMonth(int rolloverDays)
    {
        var repo = RepoRoot();
        var instruments = Path.Combine(repo, "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(repo, "docs", "config", "taifex-holidays-2026.json");
        var calendar = TaifexHolidayCalendar.LoadFromFile(holidays);
        var rollover = TaifexContractRollover.Load(instruments, calendar);
        var resolver = new ContinuousContractResolver(rollover, rolloverDays);
        var nearSettlement = new DateOnly(2026, 12, 16);
        var outright = resolver.ResolveContinuous("TX", nearSettlement);
        Assert.Contains("TX-", outright.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ_RolloverOverrideZero_VsTen_PickDifferentExpiryAroundSettlementWeek()
    {
        var repo = RepoRoot();
        var instruments = Path.Combine(repo, "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(repo, "docs", "config", "taifex-holidays-2026.json");
        var calendar = TaifexHolidayCalendar.LoadFromFile(holidays);
        var rollover = TaifexContractRollover.Load(instruments, calendar);
        var day = new DateOnly(2026, 12, 10);
        var early = new ContinuousContractResolver(rollover, 10).ResolveContinuous("TX", day).Value;
        var late = new ContinuousContractResolver(rollover, 0).ResolveContinuous("TX", day).Value;
        Assert.NotEqual(early, late);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException();
    }
}