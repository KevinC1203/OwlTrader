namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class ExhaustiveBarModeOptimizerTests
{
    [Fact]
    public void REQ_Optimizer_Exhaustive_CountsCombinationsAndRanksByNetProfit()
    {
        var bars = BuildTrendBars(80);
        var template = TemplateRequest(bars);
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var catalog = new StrategyCatalog();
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
            MaxCombinations = 5_000,
            ParameterRanges =
            [
                new OptimizationParameterRangeSpec("FastLength", true, "5", "7", "1"),
                new OptimizationParameterRangeSpec("SlowLength", true, "20", "22", "1"),
            ],
            Objective = OptimizationObjective.NetProfit,
            MinTrades = 0,
            TopN = 5,
        };

        var baseline = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["FastLength"] = "10",
            ["SlowLength"] = "30",
            ["UseData2Filter"] = "false",
        };

        Assert.Equal(9, ParameterGrid.CountCombinationRows(request.ParameterRanges));
        var result = BarModeOptimizationOrchestrator.Run(request, runner, baseline);
        Assert.Equal(9, result.EvaluatedCombinations);
        Assert.NotEmpty(result.Results);
        Assert.True(result.Results[0].NetProfit >= result.Results[^1].NetProfit || result.Results.Count == 1);
    }

    [Fact]
    public void REQ_Optimizer_Exhaustive_MinTradesFilterExcludesLowTradeRows()
    {
        var bars = BuildTrendBars(80);
        var template = TemplateRequest(bars);
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var catalog = new StrategyCatalog();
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
            MaxCombinations = 100,
            ParameterRanges =
            [
                new OptimizationParameterRangeSpec("FastLength", true, "5", "6", "1"),
            ],
            MinTrades = 50,
            TopN = 10,
        };

        var baseline = new Dictionary<string, string>(StringComparer.Ordinal) { ["SlowLength"] = "30", ["UseData2Filter"] = "false" };
        var result = BarModeOptimizationOrchestrator.Run(request, runner, baseline);
        Assert.Empty(result.Results);
    }

    private static BarModeBacktestRequest TemplateRequest(IReadOnlyList<Bar> bars)
    {
        var catalog = new StrategyCatalog();
        return new BarModeBacktestRequest
        {
            Strategy = catalog.Create("sma-cross", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["FastLength"] = "10",
                ["SlowLength"] = "30",
                ["UseData2Filter"] = "false",
            })!,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            CommissionPerUnit = 50m,
            SlippagePerUnit = 0m,
            PointValueTwd = 200m,
        };
    }

    private static List<Bar> BuildTrendBars(int count)
    {
        var bars = new List<Bar>(count);
        for (var i = 0; i < count; i++)
        {
            var close = 10000m + i * 10m;
            bars.Add(new Bar
            {
                InstrumentId = new InstrumentId("TX"),
                BarType = BarAggregation.OneMinute,
                Open = new Price(close),
                High = new Price(close + 5),
                Low = new Price(close - 5),
                Close = new Price(close),
                Volume = new Quantity(1),
                StartTimestamp = new UtcNanoseconds(i * 60_000_000_000L),
                EndTimestamp = new UtcNanoseconds((i + 1) * 60_000_000_000L),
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