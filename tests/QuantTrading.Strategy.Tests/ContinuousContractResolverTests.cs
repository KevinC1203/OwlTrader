namespace QuantTrading.Strategy.Tests;

using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

public sealed class ContinuousContractResolverTests
{
    [Fact]
    public void REQ_ContinuousContractResolver_MapsTxf1ToOutright()
    {
        var repo = FindRepoRoot();
        var instruments = Path.Combine(repo, "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(repo, "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var resolver = new ContinuousContractResolver(rollover, rolloverDaysBeforeSettlement: 2);
        var outright = resolver.ResolveContinuous("TXF1", new DateOnly(2026, 12, 1));
        Assert.Contains("TX", outright.Value, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("repo root not found");
    }
}