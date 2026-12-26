namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.TradingCalendar;

public sealed class ChartSymbolScopeHelperTests
{
    [Fact]
    public void REQ_SymbolParity_AC07_ChartScope_MatchesOutrightWithoutCrossProduct()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var store = new SymbolSettingsStore(root, instruments, holidays, taifex);

        var scope = ChartSymbolScopeHelper.TryBuildScope(store, "MTX", DateTimeOffset.UtcNow);
        Assert.NotNull(scope);
        Assert.True(ChartSymbolScopeHelper.SymbolBelongsToChart("MTX-202701", scope));
        Assert.True(ChartSymbolScopeHelper.SymbolBelongsToChart("MXFA7", scope));
        Assert.False(ChartSymbolScopeHelper.SymbolBelongsToChart("TX-202703", scope));
        Assert.False(ChartSymbolScopeHelper.SymbolBelongsToChart("TXFA7", scope));
    }

  [Fact]
    public void REQ_SymbolParity_AC08_ContinuousChartScope_MatchesActiveSegment()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var store = new SymbolSettingsStore(root, instruments, holidays, taifex);

        var scope = ChartSymbolScopeHelper.TryBuildScope(store, "MTX_CONT", DateTimeOffset.UtcNow);
        Assert.NotNull(scope);
        Assert.True(ChartSymbolScopeHelper.SymbolBelongsToChart("MTX-202701", scope));
        Assert.False(ChartSymbolScopeHelper.SymbolBelongsToChart("2330", scope));
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}