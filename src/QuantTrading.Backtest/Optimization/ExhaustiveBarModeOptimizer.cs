namespace QuantTrading.Backtest.Optimization;

using System.Collections.Concurrent;

public static class ExhaustiveBarModeOptimizer
{
    public static IReadOnlyList<(IReadOnlyDictionary<string, string> Parameters, BarModePerformanceMetrics Metrics)> Optimize(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters)
    {
        var total = ParameterGrid.CountCombinationRows(request.ParameterRanges);
        if (total > request.MaxCombinations)
        {
            throw new InvalidOperationException(
                $"Exhaustive optimization would evaluate {total} combinations, exceeding the cap of {request.MaxCombinations}.");
        }

        var bag = new ConcurrentBag<(IReadOnlyDictionary<string, string>, BarModePerformanceMetrics)>();
        var combinations = ParameterGrid.EnumerateExhaustive(request.ParameterRanges, baselineParameters).ToList();
        Parallel.ForEach(
            combinations,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            combo =>
            {
                var metrics = runner.Evaluate(combo, null);
                bag.Add((combo, metrics));
            });

        return bag.OrderByDescending(static r => r.Item2.NetProfit).ToList();
    }
}