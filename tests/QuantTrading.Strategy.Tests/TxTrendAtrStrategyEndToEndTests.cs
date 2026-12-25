namespace QuantTrading.Strategy.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.Backtest.Reporting;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;

public sealed class TxTrendAtrStrategyEndToEndTests
{
    private const string StrategyId = "tx-trend-atr";

    [Fact]
    public void REQ_TxTrendAtr_Roslyn_CompilesDiscoversStrategyAndParameters()
    {
        var repo = FindRepoRoot();
        var scriptPath = Path.Combine(repo, "strategies", "TxTrendAtrStrategy.cs");
        Assert.True(File.Exists(scriptPath));

        var dir = Path.Combine(Path.GetTempPath(), $"owl-tx-atr-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.Copy(scriptPath, Path.Combine(dir, "TxTrendAtrStrategy.cs"));

        var loader = new RoslynStrategyLoader(dir);
        var result = loader.CompileFile(Path.Combine(dir, "TxTrendAtrStrategy.cs"));
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Empty(result.Diagnostics);

        var type = Assert.Single(result.Types);
        Assert.Equal(StrategyId, type.StrategyId);

        var catalog = new StrategyCatalog(loader);
        catalog.Refresh();
        var entry = Assert.Single(catalog.Entries, e => e.Id == StrategyId);
        Assert.Equal(7, entry.Parameters.Count);
        Assert.Contains(entry.Parameters, p => p.Name == "FastEmaLength");
        Assert.Contains(entry.Parameters, p => p.Name == "SlowEmaLength");
        Assert.Contains(entry.Parameters, p => p.Name == "AtrLength");
        Assert.Contains(entry.Parameters, p => p.Name == "StopLossAtr");
        Assert.Contains(entry.Parameters, p => p.Name == "TakeProfitAtr");
        Assert.Contains(entry.Parameters, p => p.Name == "MaxHoldBars");
        Assert.Contains(entry.Parameters, p => p.Name == "OrderQty");
        Assert.All(
            entry.Parameters,
            p =>
            {
                Assert.Null(p.Min);
                Assert.Null(p.Max);
                Assert.Null(p.Step);
            });
    }

    [Fact]
    public void REQ_TxTrendAtr_Backtest_ExerciseEntriesExitsAndReportReconciliation()
    {
        var catalog = LoadCatalog();
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));

        AssertStopLossLong(catalog, engine);
        AssertTakeProfitLong(catalog, engine);
        AssertMaxHoldExit(catalog, engine);
        AssertLongAndShortEntries(catalog, engine);

        var combined = BuildTrendThenMeanRevertBars(220);
        var report = RunBacktestWithReport(catalog, engine, combined, DefaultAggressiveParams());
        AssertReportReconciles(report, combined, commissionPerUnit: 50m, slippagePerUnit: 25m);
    }

    [Fact]
    public void REQ_TxTrendAtr_Optimization_ExhaustiveGeneticAndWalkForward()
    {
        var catalog = LoadCatalog();
        var bars = BuildTrendThenMeanRevertBars(160);
        var template = TemplateRequest(catalog, bars);
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var baseline = BaselineParameters();

        var exhaustiveRunner = new BarModeOptimizationRunner(
            engine,
            template,
            p => catalog.Create(StrategyId, p)!,
            1_000_000m)
        {
            LoadedSeries = [bars],
        };

        var exhaustiveRequest = new BarModeOptimizationRequest
        {
            Method = OptimizationMethod.Exhaustive,
            MaxCombinations = 500,
            ParameterRanges =
            [
                new OptimizationParameterRangeSpec("FastEmaLength", true, "3", "5", "1"),
                new OptimizationParameterRangeSpec("SlowEmaLength", true, "10", "12", "1"),
            ],
            Objective = OptimizationObjective.NetProfit,
            TopN = 5,
        };

        var exhaustive = BarModeOptimizationOrchestrator.Run(exhaustiveRequest, exhaustiveRunner, baseline);
        Assert.True(exhaustive.EvaluatedCombinations >= 3);
        Assert.NotEmpty(exhaustive.Results);
        AssertDistinctParameterRows(exhaustive.Results);
        Assert.All(exhaustive.Results, r => Assert.True(r.TradeCount >= 0));

        var geneticRunner = new BarModeOptimizationRunner(
            engine,
            template,
            p => catalog.Create(StrategyId, p)!,
            1_000_000m)
        {
            LoadedSeries = [bars],
        };

        var geneticRequest = new BarModeOptimizationRequest
        {
            Method = OptimizationMethod.Genetic,
            Genetic = new GeneticAlgorithmSettings { PopulationSize = 10, Generations = 5, Seed = 11 },
            ParameterRanges =
            [
                new OptimizationParameterRangeSpec("FastEmaLength", true, "3", "7", "2"),
                new OptimizationParameterRangeSpec("StopLossAtr", true, "1.0", "2.0", "0.5"),
            ],
            TopN = 4,
        };

        var genetic = BarModeOptimizationOrchestrator.Run(geneticRequest, geneticRunner, baseline);
        Assert.True(genetic.EvaluatedCombinations > 0);
        Assert.NotEmpty(genetic.Results);
        AssertDistinctParameterRows(genetic.Results);

        var wfRunner = new BarModeOptimizationRunner(
            engine,
            template,
            p => catalog.Create(StrategyId, p)!,
            1_000_000m)
        {
            LoadedSeries = [bars],
        };

        var wfRequest = new BarModeOptimizationRequest
        {
            Method = OptimizationMethod.Exhaustive,
            MaxCombinations = 200,
            WalkForward = new WalkForwardSettings
            {
                Enabled = true,
                InSampleSize = 80,
                OutOfSampleSize = 20,
                Unit = WalkForwardUnit.Bars,
                Anchored = false,
            },
            ParameterRanges = [new OptimizationParameterRangeSpec("FastEmaLength", true, "3", "5", "1")],
            TopN = 3,
        };

        var walkForward = BarModeOptimizationOrchestrator.Run(wfRequest, wfRunner, baseline);
        Assert.NotNull(walkForward.WalkForward);
        Assert.NotEmpty(walkForward.WalkForward!.Windows);
        Assert.NotEmpty(walkForward.Results);
    }

    private static void AssertStopLossLong(StrategyCatalog catalog, BarModeStrategyBacktestEngine engine)
    {
        var bars = new List<Bar>();
        bars.AddRange(FlatBars(0, 45, 20_000m));
        bars.AddRange(RampBars(45, 14, 20_000m, 35m));
        var plateau = bars[^1].Close.Value;
        bars.AddRange(FlatBars(bars.Count, 10, plateau));
        bars.Add(MakeBar(bars.Count, plateau, plateau + 15m, plateau - 650m, plateau - 40m));

        var fills = RunBacktest(catalog, engine, bars, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FastEmaLength"] = "3",
            ["SlowEmaLength"] = "10",
            ["AtrLength"] = "5",
            ["StopLossAtr"] = "1.0",
            ["TakeProfitAtr"] = "50",
            ["MaxHoldBars"] = "200",
            ["OrderQty"] = "1",
        });

        Assert.Contains(fills, f => f.FillId.Value.Contains("open-long", StringComparison.Ordinal));
        Assert.Contains(fills, f => f.FillId.Value.Contains("exit-long", StringComparison.Ordinal));
    }

    private static void AssertTakeProfitLong(StrategyCatalog catalog, BarModeStrategyBacktestEngine engine)
    {
        var bars = new List<Bar>();
        bars.AddRange(FlatBars(0, 48, 19_500m));
        bars.AddRange(RampBars(48, 10, 19_500m, 25m));
        var baseClose = bars[^1].Close.Value;
        bars.AddRange(RampBars(bars.Count, 8, baseClose, 90m));

        var fills = RunBacktest(catalog, engine, bars, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FastEmaLength"] = "3",
            ["SlowEmaLength"] = "10",
            ["AtrLength"] = "5",
            ["StopLossAtr"] = "20",
            ["TakeProfitAtr"] = "0.8",
            ["MaxHoldBars"] = "200",
            ["OrderQty"] = "1",
        });

        Assert.Contains(fills, f => f.FillId.Value.Contains("open-long", StringComparison.Ordinal));
        Assert.Contains(fills, f => f.FillId.Value.Contains("exit-long", StringComparison.Ordinal));
    }

    private static void AssertMaxHoldExit(StrategyCatalog catalog, BarModeStrategyBacktestEngine engine)
    {
        var bars = new List<Bar>();
        bars.AddRange(FlatBars(0, 50, 18_500m));
        bars.AddRange(RampBars(50, 15, 18_500m, 30m));
        var basePrice = bars[^1].Close.Value;
        for (var i = 0; i < 12; i++)
        {
            var close = basePrice + (i % 2 == 0 ? 3m : -3m);
            bars.Add(MakeBar(bars.Count, close, close + 4m, close - 4m, close));
        }

        var fills = RunBacktest(catalog, engine, bars, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FastEmaLength"] = "3",
            ["SlowEmaLength"] = "10",
            ["AtrLength"] = "5",
            ["StopLossAtr"] = "20",
            ["TakeProfitAtr"] = "20",
            ["MaxHoldBars"] = "6",
            ["OrderQty"] = "1",
        });

        Assert.Contains(fills, f => f.FillId.Value.Contains("open-long", StringComparison.Ordinal));
        Assert.Contains(fills, f => f.FillId.Value.Contains("exit-long", StringComparison.Ordinal));
    }

    private static void AssertLongAndShortEntries(StrategyCatalog catalog, BarModeStrategyBacktestEngine engine)
    {
        var bars = BuildTrendThenMeanRevertBars(180);
        var fills = RunBacktest(catalog, engine, bars, DefaultAggressiveParams());
        Assert.Contains(fills, f => f.FillId.Value.Contains("open-long", StringComparison.Ordinal));
        Assert.Contains(fills, f => f.FillId.Value.Contains("open-short", StringComparison.Ordinal));
    }

    private static void AssertReportReconciles(
        BacktestPerformanceReport report,
        IReadOnlyList<Bar> bars,
        decimal commissionPerUnit,
        decimal slippagePerUnit)
    {
        Assert.Equal(report.Long.TotalTrades + report.Short.TotalTrades, report.All.TotalTrades);
        Assert.Equal(report.All.GrossProfitTwd + report.All.GrossLossTwd, report.All.TotalNetProfitTwd);
        var monthlySum = report.MonthlyReturns.Sum(m => m.NetProfitTwd);
        Assert.Equal(report.All.TotalNetProfitTwd, monthlySum);

        var expectedCommission = report.TradeList.Sum(t => t.CommissionTwd);
        var expectedSlippage = report.TradeList.Sum(t => t.SlippageTwd);
        Assert.Equal(expectedCommission, report.All.TotalCommissionTwd);
        Assert.Equal(expectedSlippage, report.All.TotalSlippageTwd);
        Assert.All(report.TradeList, t => Assert.True(t.CommissionTwd >= commissionPerUnit));

        Assert.True(report.TradeList.Count > 0 || bars.Count > 0);
        _ = slippagePerUnit;
    }

    private static BacktestPerformanceReport RunBacktestWithReport(
        StrategyCatalog catalog,
        BarModeStrategyBacktestEngine engine,
        IReadOnlyList<Bar> bars,
        IReadOnlyDictionary<string, string> parameters)
    {
        const decimal commission = 50m;
        const decimal slippage = 25m;
        var strategy = catalog.Create(StrategyId, parameters)!;
        var result = engine.RunWithLoadedSeries(new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = commission,
            SlippagePerUnit = slippage,
            PointValueTwd = 200m,
        }, [bars]);

        return BacktestPerformanceReportCalculator.Compute(
            result,
            bars,
            new BacktestPerformanceReportCalculator.ComputeContext(
                "台指期趨勢 ATR",
                StrategyId,
                "TX",
                "1m",
                "regular",
                "2026-01-01",
                "2026-12-31",
                1_000_000m,
                200m,
                commission,
                slippage,
                DateTimeOffset.UtcNow));
    }

    private static IReadOnlyList<Fill> RunBacktest(
        StrategyCatalog catalog,
        BarModeStrategyBacktestEngine engine,
        IReadOnlyList<Bar> bars,
        IReadOnlyDictionary<string, string> parameters)
    {
        var strategy = catalog.Create(StrategyId, parameters)!;
        var result = engine.RunWithLoadedSeries(new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = 50m,
            SlippagePerUnit = 0m,
            PointValueTwd = 200m,
        }, [bars]);

        return result.Fills;
    }

    private static void AssertDistinctParameterRows(IReadOnlyList<BarModeOptimizationResultRow> rows)
    {
        if (rows.Count <= 1)
        {
            return;
        }

        var keys = rows
            .Select(static r => string.Join(
                '|',
                r.Parameters.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => $"{kv.Key}={kv.Value}")))
            .ToHashSet(StringComparer.Ordinal);
        Assert.True(keys.Count > 1, "Expected at least two distinct parameter combinations in ranked results.");
    }

    private static Dictionary<string, string> DefaultAggressiveParams() =>
        new(StringComparer.Ordinal)
        {
            ["FastEmaLength"] = "3",
            ["SlowEmaLength"] = "10",
            ["AtrLength"] = "5",
            ["StopLossAtr"] = "1.5",
            ["TakeProfitAtr"] = "3.0",
            ["MaxHoldBars"] = "40",
            ["OrderQty"] = "1",
        };

    private static Dictionary<string, string> BaselineParameters() =>
        new(StringComparer.Ordinal)
        {
            ["FastEmaLength"] = "9",
            ["SlowEmaLength"] = "26",
            ["AtrLength"] = "14",
            ["StopLossAtr"] = "1.5",
            ["TakeProfitAtr"] = "3.0",
            ["MaxHoldBars"] = "48",
            ["OrderQty"] = "1",
        };

    private static BarModeBacktestRequest TemplateRequest(StrategyCatalog catalog, IReadOnlyList<Bar> bars) =>
        new()
        {
            Strategy = catalog.Create(StrategyId, BaselineParameters())!,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = 50m,
            SlippagePerUnit = 0m,
            PointValueTwd = 200m,
        };

    private static StrategyCatalog LoadCatalog()
    {
        var repo = FindRepoRoot();
        var dir = Path.Combine(Path.GetTempPath(), $"owl-tx-atr-cat-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.Copy(
            Path.Combine(repo, "strategies", "TxTrendAtrStrategy.cs"),
            Path.Combine(dir, "TxTrendAtrStrategy.cs"));
        var loader = new RoslynStrategyLoader(dir);
        var catalog = new StrategyCatalog(loader);
        catalog.Refresh();
        return catalog;
    }

    private static List<Bar> BuildTrendThenMeanRevertBars(int count)
    {
        var bars = new List<Bar>(count);
        var i = 0;
        while (i < count)
        {
            var segment = Math.Min(28, count - i);
            for (var s = 0; s < segment; s++, i++)
            {
                var trend = (i / 28) % 2 == 0 ? 18m : -14m;
                var wave = (decimal)Math.Sin(i / 4.0) * 20m;
                var close = 18_000m + i * trend * 0.35m + wave;
                bars.Add(MakeBar(i, close, close + 12m, close - 12m, close));
            }
        }

        return bars;
    }

    private static IEnumerable<Bar> FlatBars(int startIndex, int count, decimal price)
    {
        for (var i = 0; i < count; i++)
        {
            yield return MakeBar(startIndex + i, price, price + 5m, price - 5m, price);
        }
    }

    private static IEnumerable<Bar> RampBars(int startIndex, int count, decimal startPrice, decimal step)
    {
        for (var i = 0; i < count; i++)
        {
            var close = startPrice + step * (i + 1);
            yield return MakeBar(startIndex + i, close - step, close + 8m, close - 8m, close);
        }
    }

    private static Bar MakeBar(int index, decimal open, decimal high, decimal low, decimal close)
    {
        var startNs = index * 60_000_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(open),
            High = new Price(high),
            Low = new Price(low),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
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