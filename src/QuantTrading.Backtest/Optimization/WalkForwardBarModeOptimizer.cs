namespace QuantTrading.Backtest.Optimization;

using System.Diagnostics;
using QuantTrading.Domain;

public static class WalkForwardBarModeOptimizer
{
    public static BarModeOptimizationRunResult Run(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters,
        Stopwatch sw)
    {
        var data1 = runner.LoadedSeries.Count > 0
            ? runner.LoadedSeries[0]
            : throw new InvalidOperationException("No bars loaded for walk-forward.");
        var windows = BuildWindows(data1, request.WalkForward);
        if (windows.Count == 0)
        {
            throw new InvalidOperationException("Walk-forward produced no windows for the loaded bar range.");
        }

        var wfWindows = new List<WalkForwardWindowResult>();
        decimal combinedOosNet = 0m;
        int combinedOosTrades = 0;
        decimal combinedOosMaxDd = 0m;
        decimal sumIsNet = 0m;
        var allIsRows = new List<(IReadOnlyDictionary<string, string>, BarModePerformanceMetrics)>();
        var innerRequest = request with { WalkForward = request.WalkForward with { Enabled = false } };

        foreach (var (index, isStart, isEnd, oosStart, oosEnd) in windows)
        {
            var isSeries = BarModeOptimizationRunner.SliceSeries(runner.LoadedSeries, isStart, isEnd);
            var isRows = OptimizeOnSlice(innerRequest, runner, baselineParameters, isSeries);
            var ranked = BarModeOptimizationOrchestrator.RankResults(
                isRows,
                request.Objective,
                request.MinTrades,
                1);
            if (ranked.Count == 0)
            {
                continue;
            }

            var best = ranked[0];
            allIsRows.Add((best.Parameters, new BarModePerformanceMetrics(
                best.NetProfit,
                best.TotalFees,
                best.TradeCount,
                best.WinRate,
                best.ProfitFactor,
                best.MaxDrawdown,
                best.SharpeRatio,
                best.ReturnOverMaxDrawdown)));
            sumIsNet += best.NetProfit;

            var oosSeries = BarModeOptimizationRunner.SliceSeries(runner.LoadedSeries, oosStart, oosEnd);
            var oosMetrics = runner.Evaluate(best.Parameters, oosSeries);
            combinedOosNet += oosMetrics.NetProfit;
            combinedOosTrades += oosMetrics.TradeCount;
            combinedOosMaxDd = Math.Max(combinedOosMaxDd, oosMetrics.MaxDrawdown);

            wfWindows.Add(new WalkForwardWindowResult(
                index,
                isStart,
                isEnd,
                oosStart,
                oosEnd,
                best.Parameters,
                best.NetProfit,
                oosMetrics.NetProfit,
                oosMetrics.TradeCount,
                oosMetrics.WinRate,
                oosMetrics.MaxDrawdown));
        }

        sw.Stop();
        var efficiency = sumIsNet > 0m ? (double)(combinedOosNet / sumIsNet) : 0d;
        var summary = new WalkForwardSummary
        {
            Windows = wfWindows,
            CombinedOosNetProfit = combinedOosNet,
            CombinedOosTrades = combinedOosTrades,
            CombinedOosMaxDrawdown = combinedOosMaxDd,
            EfficiencyRatio = efficiency,
        };

        return new BarModeOptimizationRunResult
        {
            TotalCombinations = ParameterGrid.CountCombinationRows(request.ParameterRanges) * windows.Count,
            EvaluatedCombinations = runner.CacheCount,
            ElapsedMs = sw.ElapsedMilliseconds,
            Results = BarModeOptimizationOrchestrator.RankResults(allIsRows, request.Objective, request.MinTrades, request.TopN),
            WalkForward = summary,
        };
    }

    private static IReadOnlyList<(IReadOnlyDictionary<string, string>, BarModePerformanceMetrics)> OptimizeOnSlice(
        BarModeOptimizationRequest request,
        BarModeOptimizationRunner runner,
        IReadOnlyDictionary<string, string> baselineParameters,
        IReadOnlyList<IReadOnlyList<Bar>> slice)
    {
        if (request.Method == OptimizationMethod.Genetic)
        {
            return GeneticBarModeOptimizer.OptimizeOnSeries(request, runner, baselineParameters, slice);
        }

        var combinations = ParameterGrid.EnumerateExhaustive(request.ParameterRanges, baselineParameters).ToList();
        if (combinations.Count > request.MaxCombinations)
        {
            throw new InvalidOperationException(
                $"Walk-forward in-sample grid has {combinations.Count} combinations, exceeding cap {request.MaxCombinations}.");
        }

        return combinations.Select(c => (c, runner.Evaluate(c, slice))).ToList();
    }

    public static IReadOnlyList<(int Index, int IsStart, int IsEnd, int OosStart, int OosEnd)> BuildWindows(
        IReadOnlyList<Bar> bars,
        WalkForwardSettings wf)
    {
        var total = bars.Count;
        if (total < 10)
        {
            return [];
        }

        var (isSize, oosSize) = ResolveWindowSizes(bars, wf, total);
        if (isSize <= 0 || oosSize <= 0 || isSize + oosSize > total)
        {
            return [];
        }

        var windows = new List<(int, int, int, int, int)>();
        if (wf.Anchored)
        {
            var oosCursor = isSize;
            var index = 0;
            while (oosCursor + oosSize <= total)
            {
                windows.Add((index, 0, oosCursor, oosCursor, oosCursor + oosSize));
                oosCursor += oosSize;
                index++;
            }
        }
        else
        {
            var isStart = 0;
            var index = 0;
            while (isStart + isSize + oosSize <= total)
            {
                var isEnd = isStart + isSize;
                var oosStart = isEnd;
                var oosEnd = oosStart + oosSize;
                windows.Add((index, isStart, isEnd, oosStart, oosEnd));
                isStart += oosSize;
                index++;
            }
        }

        return windows;
    }

    private static (int IsSize, int OosSize) ResolveWindowSizes(IReadOnlyList<Bar> bars, WalkForwardSettings wf, int total)
    {
        return wf.Unit switch
        {
            WalkForwardUnit.Percent => (
                Math.Max(1, total * wf.InSampleSize / 100),
                Math.Max(1, total * wf.OutOfSampleSize / 100)),
            WalkForwardUnit.Days => (
                CountBarsForDays(bars, 0, wf.InSampleSize),
                CountBarsForDays(bars, 0, wf.OutOfSampleSize)),
            _ => (wf.InSampleSize, wf.OutOfSampleSize),
        };
    }

    private static int CountBarsForDays(IReadOnlyList<Bar> bars, int startIndex, int days)
    {
        if (days <= 0 || startIndex >= bars.Count)
        {
            return 0;
        }

        var tz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");
        var firstMs = bars[startIndex].EndTimestamp.Value / 1_000_000L;
        var firstDay = TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.FromUnixTimeMilliseconds(firstMs).UtcDateTime, tz).Date;
        var lastAllowed = firstDay.AddDays(days);
        var count = 0;
        for (var i = startIndex; i < bars.Count; i++)
        {
            var ms = bars[i].EndTimestamp.Value / 1_000_000L;
            var day = TimeZoneInfo.ConvertTimeFromUtc(DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime, tz).Date;
            if (day >= lastAllowed)
            {
                break;
            }

            count++;
        }

        return Math.Max(1, count);
    }
}