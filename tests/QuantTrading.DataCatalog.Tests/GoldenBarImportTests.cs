namespace QuantTrading.DataCatalog.Tests;

using QuantTrading.DataValidation;
using QuantTrading.Domain;

public sealed class GoldenBarImportTests
{
    [Fact]
    public void REQ010_GLD_DATA_01_golden_sample_bars_load_and_pass_md_invariants()
    {
        var path = Path.Combine(GetGoldenRoot(), "bars", "TX_202401_1m.sample.csv");
        var bars = GoldenBarCsvReader.ReadFile(path);
        Assert.Equal(3, bars.Count);

        var report = BarSeriesValidator.Validate(bars);
        Assert.False(report.HasErrors, string.Join("; ", report.Issues.Select(i => i.Message)));

        foreach (var bar in bars)
        {
            TradingInvariants.AssertInvMd1(bar);
        }
    }

    private static string GetGoldenRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "fixtures", "golden"));
}