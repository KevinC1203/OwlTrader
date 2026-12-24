namespace QuantTrading.Backtest.Optimization;

using System.Collections.Concurrent;
using System.Diagnostics;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class BarModeOptimizationRunner
{
    private readonly BarModeStrategyBacktestEngine _engine;
    private readonly BarModeBacktestRequest _requestTemplate;
    private readonly Func<IReadOnlyDictionary<string, string>, StrategyBase> _createStrategy;
    private readonly decimal _initialCapital;
    private readonly decimal _pointValueTwd;
    private readonly ConcurrentDictionary<string, BarModePerformanceMetrics> _cache = new(StringComparer.Ordinal);

    public BarModeOptimizationRunner(
        BarModeStrategyBacktestEngine engine,
        BarModeBacktestRequest requestTemplate,
        Func<IReadOnlyDictionary<string, string>, StrategyBase> createStrategy,
        decimal initialCapital)
    {
        _engine = engine;
        _requestTemplate = requestTemplate;
        _createStrategy = createStrategy;
        _initialCapital = initialCapital;
        _pointValueTwd = requestTemplate.PointValueTwd;
    }

    public IReadOnlyList<IReadOnlyList<Bar>> LoadedSeries { get; init; } = [];

    public BarModePerformanceMetrics Evaluate(IReadOnlyDictionary<string, string> parameters, IReadOnlyList<IReadOnlyList<Bar>>? seriesOverride = null)
    {
        var series = seriesOverride ?? LoadedSeries;
        var key = $"{BuildSeriesSliceKey(series)}|{BuildParameterKey(parameters)}";
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var strategy = _createStrategy(parameters);
        if (series.Count > 0)
        {
            var data1Count = series[0].Count;
            if (data1Count > 0 && strategy.MaxBarsBack > data1Count)
            {
                strategy.MaxBarsBack = data1Count;
            }
        }

        var request = _requestTemplate with { Strategy = strategy };
        BarModeBacktestResult result;
        try
        {
            result = _engine.RunWithLoadedSeries(request, series);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("MaxBarsBack", StringComparison.Ordinal))
        {
            var invalid = new BarModePerformanceMetrics(0m, 0m, 0, 0d, 0d, 0m, 0d, 0d);
            _cache[key] = invalid;
            return invalid;
        }

        var data1 = series.Count > 0 ? series[0] : Array.Empty<Bar>();
        var metrics = BarModePerformanceAnalyzer.Analyze(
            result,
            _initialCapital,
            _pointValueTwd,
            data1,
            _requestTemplate.SlippagePerUnit);
        _cache[key] = metrics;
        return metrics;
    }

    public static string BuildParameterKey(IReadOnlyDictionary<string, string> parameters) =>
        string.Join('|', parameters.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => $"{kv.Key}={kv.Value}"));

    private static string BuildSeriesSliceKey(IReadOnlyList<IReadOnlyList<Bar>> series)
    {
        if (series.Count == 0 || series[0].Count == 0)
        {
            return "bars:0";
        }

        var data1 = series[0];
        return $"bars:{data1.Count}:{data1[0].EndTimestamp.Value}:{data1[^1].EndTimestamp.Value}";
    }

    public int CacheCount => _cache.Count;

    public static IReadOnlyList<IReadOnlyList<Bar>> SliceSeries(
        IReadOnlyList<IReadOnlyList<Bar>> full,
        int startBar,
        int endBarExclusive)
    {
        if (endBarExclusive <= startBar)
        {
            throw new ArgumentOutOfRangeException(nameof(endBarExclusive));
        }

        var sliced = new List<IReadOnlyList<Bar>>(full.Count);
        foreach (var series in full)
        {
            var end = Math.Min(endBarExclusive, series.Count);
            if (startBar >= end)
            {
                sliced.Add([]);
            }
            else
            {
                sliced.Add(series.Skip(startBar).Take(end - startBar).ToList());
            }
        }

        return sliced;
    }
}

public static class BarModeOptimizationOrchestrator
{
    public static BarModeOptimizationRunResult Run(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters)
    {
        var sw = Stopwatch.StartNew();
        if (request.WalkForward.Enabled)
        {
            return WalkForwardBarModeOptimizer.Run(request, runner, baselineParameters, sw);
        }

        var rows = request.Method switch
        {
            OptimizationMethod.Genetic => GeneticBarModeOptimizer.Optimize(request, runner, baselineParameters),
            _ => ExhaustiveBarModeOptimizer.Optimize(request, runner, baselineParameters),
        };

        sw.Stop();
        var total = request.Method == OptimizationMethod.Exhaustive
            ? ParameterGrid.CountCombinationRows(request.ParameterRanges)
            : (long)request.Genetic.PopulationSize * request.Genetic.Generations;

        return new BarModeOptimizationRunResult
        {
            TotalCombinations = total,
            EvaluatedCombinations = runner.CacheCount,
            ElapsedMs = sw.ElapsedMilliseconds,
            Results = RankResults(rows, request.Objective, request.MinTrades, request.TopN),
        };
    }

    internal static IReadOnlyList<BarModeOptimizationResultRow> RankResults(
        IReadOnlyList<(IReadOnlyDictionary<string, string> Parameters, BarModePerformanceMetrics Metrics)> rows,
        OptimizationObjective objective,
        int minTrades,
        int topN)
    {
        var scored = rows
            .Select(r =>
            {
                var score = BarModePerformanceAnalyzer.ObjectiveScore(r.Metrics, objective);
                if (r.Metrics.TradeCount < minTrades)
                {
                    score = double.NegativeInfinity;
                }

                return (r.Parameters, r.Metrics, Score: score);
            })
            .Where(static r => !double.IsNegativeInfinity(r.Score))
            .GroupBy(static r => BarModeOptimizationRunner.BuildParameterKey(r.Parameters), StringComparer.Ordinal)
            .Select(static g => g.OrderByDescending(static r => r.Score).ThenByDescending(static r => r.Metrics.NetProfit).First())
            .OrderByDescending(static r => r.Score)
            .ThenByDescending(static r => r.Metrics.NetProfit)
            .Take(Math.Max(1, topN))
            .Select((r, index) => ToRow(index + 1, r.Parameters, r.Metrics, r.Score))
            .ToList();

        return scored;
    }

    internal static BarModeOptimizationResultRow ToRow(
        int rank,
        IReadOnlyDictionary<string, string> parameters,
        BarModePerformanceMetrics metrics,
        double objectiveScore) =>
        new()
        {
            Rank = rank,
            Parameters = new Dictionary<string, string>(parameters, StringComparer.Ordinal),
            NetProfit = metrics.NetProfit,
            TotalFees = metrics.TotalFees,
            TradeCount = metrics.TradeCount,
            WinRate = metrics.WinRate,
            ProfitFactor = metrics.ProfitFactor,
            MaxDrawdown = metrics.MaxDrawdown,
            SharpeRatio = metrics.SharpeRatio,
            ReturnOverMaxDrawdown = metrics.ReturnOverMaxDrawdown,
            ObjectiveScore = objectiveScore,
        };
}