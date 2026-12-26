namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolSettingsExecutionMappingTests
{
    [Fact]
    public void REQ_SourceMapping_AC08_ExecutionHelper_UsesFubonMapping()
    {
        var root = RepoRoot();
        var temp = Path.Combine(Path.GetTempPath(), $"owl-exec-{Guid.NewGuid():N}.json");
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, null, temp);
        store.SaveSourceMapping(
            "MTX",
            new SymbolSourceMapping
            {
                ExecutionMappings =
                [
                    new SymbolExecutionMapping { AdapterId = "fubon", SymbolCode = "MXF", Exchange = "TAIFEX" },
                ],
            });

        var mapper = store.CreateCanonicalMapper();
        var resolved = SymbolSettingsExecutionHelper.TryResolveBrokerExecutionSymbol(mapper, "MTX");
        Assert.Equal("MXF", resolved);

        File.Delete(temp);
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}