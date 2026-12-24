namespace QuantTrading.Strategy.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy.Roslyn;

public sealed class RoslynSmaCrossScriptE2ETests
{
    [Fact]
    public void REQ_RoslynScript_SmaCrossScript_DiscoversParametersAndBacktests()
    {
        var repo = FindRepoRoot();
        var scriptPath = Path.Combine(repo, "strategies", "SmaCrossStrategy.cs");
        Assert.True(File.Exists(scriptPath));

        var dir = Path.Combine(Path.GetTempPath(), $"owl-roslyn-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.Copy(scriptPath, Path.Combine(dir, "SmaCrossStrategy.cs"));

        var loader = new RoslynStrategyLoader(dir);
        var catalog = new StrategyCatalog(loader);
        catalog.Refresh();

        var entry = catalog.Entries.FirstOrDefault(e => e.Id == "sma-cross-script");
        Assert.NotNull(entry);
        Assert.Equal(3, entry!.Parameters.Count);
        Assert.Contains(entry.Parameters, p => p.Name == "FastLength");
        Assert.Contains(entry.Parameters, p => p.Name == "SlowLength");
        Assert.Contains(entry.Parameters, p => p.Name == "UseData2Filter");

        var strategy = catalog.Create("sma-cross-script", new Dictionary<string, string>
        {
            ["FastLength"] = "5",
            ["SlowLength"] = "12",
            ["UseData2Filter"] = "false",
        });
        Assert.NotNull(strategy);
        strategy!.MaxBarsBack = 15;

        var bars = Enumerable.Range(0, 80).Select(i => OscillatingBar(i)).ToList();
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var result = engine.RunWithLoadedSeries(new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(1),
            CommissionPerUnit = 50m,
        }, [bars]);

        Assert.NotEmpty(result.Fills);
        Assert.Equal(result.Fills.Sum(f => f.Quantity.Value) * 50m, result.TotalFees);
    }

    private static Bar OscillatingBar(int i)
    {
        var wave = (i % 24) < 12 ? i % 6 : 5 - (i % 6);
        var close = 10000m + wave * 12m;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(close + 4),
            Low = new Price(close - 4),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(i * 60_000_000_000L),
            EndTimestamp = new UtcNanoseconds((i + 1) * 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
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

        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class EmptyCatalog : QuantTrading.Abstractions.IDataCatalog
    {
        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<Bar>();

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}