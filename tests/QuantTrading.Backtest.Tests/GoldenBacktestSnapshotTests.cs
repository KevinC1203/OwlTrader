namespace QuantTrading.Backtest.Tests;

using System.Text.Json;
using QuantTrading.Backtest;
using QuantTrading.Backtest.Strategies;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class GoldenBacktestSnapshotTests
{
    [Fact]
    public async Task REQ010_GLD_BT_01_golden_bars_produce_approved_manifest()
    {
        var goldenRoot = GetGoldenRoot();
        var barsPath = Path.Combine(goldenRoot, "bars", "TX_202401_1m.sample.csv");
        var expectedPath = Path.Combine(goldenRoot, "expected", "backtest_tx_limit_first_bar.snapshot.json");

        var bars = GoldenBarCsvReader.ReadFile(barsPath);
        Assert.Equal(3, bars.Count);

        var instrument = bars[0].InstrumentId;
        var start = bars[0].StartTimestamp;
        var end = new UtcNanoseconds(bars[^1].EndTimestamp.Value + 1);

        var request = new BacktestRequest
        {
            StrategyId = new StrategyId("limit-next-bar"),
            StrategyParameters = new Dictionary<string, string> { ["limit"] = "18001" },
            Instruments = [instrument],
            BarTypes = [new BarType("1m")],
            StartInclusive = start,
            EndExclusive = end,
            InitialCapital = new Money(1_000_000),
            AccountCurrency = "TWD",
            FeeModelConfiguration = "fees=0",
            SlippageModelConfiguration = "slippage=0",
            FillModelConfiguration = "slippage=0",
            DataManifestVersion = "golden-0.1.0",
        };

        BacktestEngine CreateEngine() =>
            new(
                (_, _) => Task.FromResult<IReadOnlyList<Bar>>(bars),
                _ => new LimitOnFirstBarStrategy(instrument, 18_001));

        _ = await CreateEngine().RunAsync(request, null, CancellationToken.None);
        var result = await CreateEngine().RunAsync(request, null, CancellationToken.None);

        var manifestLines = result.ReproducibilityManifest
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var expectedJson = await File.ReadAllTextAsync(expectedPath);
        using var doc = JsonDocument.Parse(expectedJson);
        var expectedLines = doc.RootElement.GetProperty("manifestLines")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();

        Assert.Equal(expectedLines, manifestLines);
        Assert.Single(result.Fills);
        Assert.Equal(18_001m, result.Fills[0].Price.Value);
    }

    private static string GetGoldenRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "fixtures", "golden"));
}