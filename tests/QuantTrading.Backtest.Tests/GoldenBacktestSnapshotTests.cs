namespace QuantTrading.Backtest.Tests;

using System.Text.Json;
using QuantTrading.Backtest;
using QuantTrading.Backtest.Strategies;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class GoldenBacktestSnapshotTests
{
    [Fact]
    public async Task REQ010_GLD_BT_01_golden_ticks_produce_approved_manifest()
    {
        var goldenRoot = GetGoldenRoot();
        var ticksPath = Path.Combine(goldenRoot, "ticks", "TX_202401.sample.csv");
        var expectedPath = Path.Combine(goldenRoot, "expected", "backtest_tx_limit_first_bar.snapshot.json");

        var ticks = GoldenTickCsvReader.ReadFile(ticksPath);
        Assert.Equal(3, ticks.Count);

        var instrument = ticks[0].InstrumentId;
        var start = ticks[0].EventTimestamp;
        var end = new UtcNanoseconds(ticks[^1].EventTimestamp.Value + 1);

        var request = new BacktestRequest
        {
            StrategyId = new StrategyId("limit-on-first-trade"),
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
            DataManifestVersion = "golden-0.2.0",
        };

        BacktestEngine CreateEngine() =>
            new(
                (_, _) => Task.FromResult<IReadOnlyList<TradeTick>>(ticks),
                _ => new LimitOnFirstTradeStrategy(instrument, 18_001));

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