namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Optimization;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class GeneticBarModeOptimizerTests
{
    [Fact]
    public void REQ_Optimizer_Genetic_SeededRunIsDeterministicAndFindsTopParameters()
    {
        var bars = BuildTrendBars(90);
        var template = TemplateRequest(bars);
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var catalog = new StrategyCatalog();

        BarModeOptimizationRunResult RunOnce()
        {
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
                Method = OptimizationMethod.Genetic,
                Genetic = new GeneticAlgorithmSettings
                {
                    PopulationSize = 12,
                    Generations = 6,
                    Seed = 42,
                },
                ParameterRanges =
                [
                    new OptimizationParameterRangeSpec("FastLength", true, "4", "12", "2"),
                    new OptimizationParameterRangeSpec("SlowLength", true, "18", "30", "3"),
                ],
                Objective = OptimizationObjective.NetProfit,
                TopN = 3,
            };

            var baseline = new Dictionary<string, string>(StringComparer.Ordinal) { ["UseData2Filter"] = "false" };
            return BarModeOptimizationOrchestrator.Run(request, runner, baseline);
        }

        var a = RunOnce();
        var b = RunOnce();
        Assert.Equal(a.EvaluatedCombinations, b.EvaluatedCombinations);
        Assert.Equal(a.Results[0].Parameters["FastLength"], b.Results[0].Parameters["FastLength"]);
        Assert.Equal(a.Results[0].Parameters["SlowLength"], b.Results[0].Parameters["SlowLength"]);
        Assert.NotEmpty(a.Results);
    }

    [Fact]
    public void REQ_Optimizer_Genetic_TopNDedupesIdenticalParameterSets()
    {
        var bars = BuildTrendBars(90);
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
            Method = OptimizationMethod.Genetic,
            Genetic = new GeneticAlgorithmSettings { PopulationSize = 8, Generations = 4, Seed = 7 },
            ParameterRanges =
            [
                new OptimizationParameterRangeSpec("FastLength", true, "6", "10", "2"),
                new OptimizationParameterRangeSpec("SlowLength", true, "20", "26", "3"),
            ],
            TopN = 10,
        };

        var baseline = new Dictionary<string, string>(StringComparer.Ordinal) { ["UseData2Filter"] = "false" };
        var result = BarModeOptimizationOrchestrator.Run(request, runner, baseline);
        var keys = result.Results
            .Select(static r => string.Join('|', r.Parameters.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => $"{kv.Key}={kv.Value}")))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(result.Results.Count, keys.Count);
        Assert.True(result.Results.Count >= 1);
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