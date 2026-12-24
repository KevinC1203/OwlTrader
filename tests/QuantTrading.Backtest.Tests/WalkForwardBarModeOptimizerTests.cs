namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class WalkForwardBarModeOptimizerTests
{
    [Fact]
    public void REQ_Optimizer_WalkForward_RollingBarsWindowsDoNotOverlapOosIntoIs()
    {
        var bars = BuildBars(120);
        var windows = WalkForwardBarModeOptimizer.BuildWindows(bars, new WalkForwardSettings
        {
            Enabled = true,
            InSampleSize = 40,
            OutOfSampleSize = 10,
            Unit = WalkForwardUnit.Bars,
            Anchored = false,
        });
        Assert.NotEmpty(windows);
        foreach (var (_, _, isEnd, oosStart, oosEnd) in windows)
        {
            Assert.Equal(isEnd, oosStart);
            Assert.True(oosEnd > oosStart);
        }
    }

    [Fact]
    public void REQ_Optimizer_WalkForward_AnchoredExpandsIsFromStart()
    {
        var bars = BuildBars(100);
        var windows = WalkForwardBarModeOptimizer.BuildWindows(bars, new WalkForwardSettings
        {
            Enabled = true,
            InSampleSize = 30,
            OutOfSampleSize = 10,
            Unit = WalkForwardUnit.Bars,
            Anchored = true,
        });
        Assert.True(windows.Count >= 2);
        foreach (var (_, isStart, _, _, _) in windows)
        {
            Assert.Equal(0, isStart);
        }
    }

    [Fact]
    public void REQ_Optimizer_WalkForward_EndToEndOptimizesIsAndEvaluatesOos()
    {
        var bars = BuildBars(100);
        var catalog = new StrategyCatalog();
        var template = new BarModeBacktestRequest
        {
            Strategy = catalog.Create("sma-cross", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["FastLength"] = "10",
                ["SlowLength"] = "25",
                ["UseData2Filter"] = "false",
            })!,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = 50m,
            PointValueTwd = 200m,
        };
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var runner = new BarModeOptimizationRunner(
            engine,
            template,
            parameters => catalog.Create("sma-cross", parameters)!,
            1_000_000m)
        {
            LoadedSeries = [bars],
        };

        var request = new BarModeOptimizationRequest
        {
            Method = OptimizationMethod.Exhaustive,
            MaxCombinations = 500,
            WalkForward = new WalkForwardSettings
            {
                Enabled = true,
                InSampleSize = 60,
                OutOfSampleSize = 10,
                Unit = WalkForwardUnit.Bars,
                Anchored = false,
            },
            ParameterRanges = [new OptimizationParameterRangeSpec("FastLength", true, "5", "7", "1")],
            TopN = 3,
        };

        var baseline = new Dictionary<string, string>(StringComparer.Ordinal) { ["SlowLength"] = "25", ["UseData2Filter"] = "false" };
        var result = BarModeOptimizationOrchestrator.Run(request, runner, baseline);
        Assert.NotNull(result.WalkForward);
        Assert.NotEmpty(result.WalkForward!.Windows);
        Assert.True(result.WalkForward.CombinedOosTrades >= 0);
    }

    [Fact]
    public void REQ_Optimizer_WalkForward_DistinctBarSlicesProduceDistinctCachedResults()
    {
        var bars = BuildBars(150);
        var catalog = new StrategyCatalog();
        var template = new BarModeBacktestRequest
        {
            Strategy = catalog.Create("sma-cross", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["FastLength"] = "10",
                ["SlowLength"] = "25",
                ["UseData2Filter"] = "false",
            })!,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = 50m,
            PointValueTwd = 200m,
        };
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var runner = new BarModeOptimizationRunner(
            engine,
            template,
            parameters => catalog.Create("sma-cross", parameters)!,
            1_000_000m)
        {
            LoadedSeries = [bars],
        };

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FastLength"] = "6",
            ["SlowLength"] = "22",
            ["UseData2Filter"] = "false",
        };
        var sliceA = BarModeOptimizationRunner.SliceSeries([bars], 0, 70);
        var sliceB = BarModeOptimizationRunner.SliceSeries([bars], 70, 120);
        var metricsA = runner.Evaluate(parameters, sliceA);
        var metricsB = runner.Evaluate(parameters, sliceB);

        Assert.Equal(2, runner.CacheCount);
        Assert.NotEqual(metricsA.NetProfit, metricsB.NetProfit);
    }

    private static List<Bar> BuildBars(int count)
    {
        var bars = new List<Bar>(count);
        for (var i = 0; i < count; i++)
        {
            var close = 10000m + (i % 20) * 5m;
            bars.Add(new Bar
            {
                InstrumentId = new InstrumentId("TX"),
                BarType = BarAggregation.OneMinute,
                Open = new Price(close),
                High = new Price(close + 3),
                Low = new Price(close - 3),
                Close = new Price(close),
                Volume = new Quantity(1),
                StartTimestamp = new UtcNanoseconds(i * 86_400_000_000_000L),
                EndTimestamp = new UtcNanoseconds((i + 1) * 86_400_000_000_000L),
                IsClosed = true,
                Source = "test",
            });
        }

        return bars;
    }

    private sealed class EmptyCatalog : QuantTrading.Abstractions.IDataCatalog
    {
        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<Bar>();

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}