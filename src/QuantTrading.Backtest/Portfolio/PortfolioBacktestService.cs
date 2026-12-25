namespace QuantTrading.Backtest.Portfolio;

using System.Globalization;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Reporting;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class PortfolioBacktestService
{
    private readonly BarHistoricalLoader _loader;
    private readonly Func<string, IReadOnlyDictionary<string, string>, StrategyBase?> _strategyFactory;

    public PortfolioBacktestService(
        BarHistoricalLoader loader,
        Func<string, IReadOnlyDictionary<string, string>, StrategyBase?> strategyFactory)
    {
        _loader = loader;
        _strategyFactory = strategyFactory;
    }

    public async Task<PortfolioBacktestReport> RunAsync(
        IReadOnlyList<PortfolioBacktestLegRequest> legs,
        CancellationToken cancellationToken)
    {
        if (legs.Count == 0)
        {
            throw new ArgumentException("At least one portfolio leg is required.", nameof(legs));
        }

        var engine = new BarModeStrategyBacktestEngine(_loader);
        var legResults = new List<PortfolioLegBacktestResult>();
        foreach (var leg in legs)
        {
            legResults.Add(await RunLegAsync(engine, leg, cancellationToken).ConfigureAwait(false));
        }

        return Combine(legResults);
    }

    private async Task<PortfolioLegBacktestResult> RunLegAsync(
        BarModeStrategyBacktestEngine engine,
        PortfolioBacktestLegRequest leg,
        CancellationToken cancellationToken)
    {
        var strategy = _strategyFactory(leg.StrategyId, leg.StrategyParameters)
            ?? throw new InvalidOperationException($"Strategy '{leg.StrategyId}' was not found.");
        strategy.MaxBarsBack = leg.MaxBarsBack;

        var data1Config = new BarDataSeriesConfig(leg.InstrumentId, leg.BarType, leg.Session);
        var loaded = await _loader.LoadAsync(
            data1Config,
            leg.StartInclusive,
            leg.EndExclusive,
            maxBars: null,
            cancellationToken).ConfigureAwait(false);

        var execSymbol = string.IsNullOrWhiteSpace(leg.ExecutionInstrumentId)
            ? leg.InstrumentId
            : leg.ExecutionInstrumentId;
        var request = new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = data1Config,
            ReferenceSeries = [],
            StartInclusive = leg.StartInclusive,
            EndExclusive = leg.EndExclusive,
            InitialCapital = leg.CapitalAllocationTwd,
            CommissionPerUnit = leg.CommissionPerUnit,
            SlippagePerUnit = leg.SlippagePerUnit,
            PointValueTwd = leg.PointValueTwd,
            DefaultOrderQuantity = leg.LotSize,
            InstrumentIdForFills = execSymbol,
        };

        var barResult = engine.RunWithLoadedSeries(request, [loaded]);
        var report = BacktestPerformanceReportCalculator.Compute(
            barResult,
            loaded,
            new BacktestPerformanceReportCalculator.ComputeContext(
                leg.Label.Length > 0 ? leg.Label : leg.StrategyId,
                leg.StrategyId,
                leg.InstrumentId,
                leg.BarType,
                leg.Session,
                null,
                null,
                leg.CapitalAllocationTwd,
                leg.PointValueTwd,
                leg.CommissionPerUnit,
                leg.SlippagePerUnit,
                DateTimeOffset.UtcNow));

        return new PortfolioLegBacktestResult(
            leg.Label.Length > 0 ? leg.Label : leg.StrategyId,
            leg.StrategyId,
            leg.CapitalAllocationTwd,
            report,
            loaded);
    }

    internal static PortfolioBacktestReport Combine(IReadOnlyList<PortfolioLegBacktestResult> legs)
    {
        var combinedEquity = MergeEquityCurves(
            legs.Select(l => (l.Label, l.InitialCapitalTwd, l.Report.EquityCurve)).ToList());
        var combinedDd = combinedEquity
            .Select(p => new BacktestEquityCurvePoint
            {
                TimeUtc = p.TimeUtc,
                EquityTwd = p.EquityTwd,
                PeakEquityTwd = p.PeakEquityTwd,
                DrawdownTwd = p.DrawdownTwd,
                DrawdownPercent = p.DrawdownPercent,
            })
            .ToList();

        var mergedTrades = legs
            .SelectMany(l => l.Report.TradeList)
            .OrderBy(static t => t.ExitTimeUtc, StringComparer.Ordinal)
            .ToList();
        var portfolioInitial = legs.Sum(l => l.InitialCapitalTwd);
        var portfolioSummary = BacktestPerformanceReportCalculator.SummarizeRoundTripTrades(
            mergedTrades,
            portfolioInitial);
        var totalNet = legs.Sum(l => l.Report.All.TotalNetProfitTwd);
        portfolioSummary.MaxDrawdownTwd = combinedEquity.Count == 0
            ? 0m
            : combinedEquity.Max(static p => -p.DrawdownTwd);
        portfolioSummary.MaxDrawdownPercent = combinedEquity.Count == 0
            ? 0d
            : combinedEquity.Max(static p => p.DrawdownPercent);
        portfolioSummary.ReturnOnMaxDrawdown = ComputeRomad(totalNet, combinedEquity);
        portfolioSummary.SharpeRatio = ComputeDailySharpe(combinedEquity);
        portfolioSummary.SortinoRatio = ComputeDailySortino(combinedEquity);

        var breakdown = legs.Select(l => new PortfolioLegBreakdown
        {
            Label = l.Label,
            StrategyId = l.StrategyId,
            NetProfitTwd = l.Report.All.TotalNetProfitTwd,
            TotalTrades = l.Report.All.TotalTrades,
            WinRatePercent = l.Report.All.WinRatePercent,
            MaxDrawdownTwd = l.Report.All.MaxDrawdownTwd,
            ContributionPercent = totalNet == 0m
                ? 0d
                : (double)(l.Report.All.TotalNetProfitTwd / totalNet) * 100d,
        }).ToList();

        var labels = legs.Select(l => l.Label).ToArray();
        var corr = BuildCorrelationMatrix(legs, labels);

        return new PortfolioBacktestReport
        {
            CombinedEquityCurve = combinedEquity,
            CombinedDrawdownCurve = combinedDd,
            PortfolioSummary = portfolioSummary,
            LegBreakdown = breakdown,
            CorrelationLabels = labels,
            CorrelationMatrix = corr,
        };
    }

    private static double ComputeRomad(decimal totalNet, IReadOnlyList<BacktestEquityCurvePoint> equity)
    {
        var maxDd = equity.Count == 0 ? 0m : equity.Max(static p => -p.DrawdownTwd);
        if (maxDd <= 0m)
        {
            return totalNet > 0m ? double.PositiveInfinity : 0d;
        }

        return (double)(totalNet / maxDd);
    }

    internal static List<BacktestEquityCurvePoint> MergeEquityCurves(
        IReadOnlyList<(string Label, decimal InitialCapital, List<BacktestEquityCurvePoint> Curve)> legs)
    {
        var times = legs
            .SelectMany(l => l.Curve.Select(p => p.TimeUtc))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static t => t, StringComparer.Ordinal)
            .ToList();

        var lastByLeg = legs.ToDictionary(l => l.Label, l => l.InitialCapital);
        var combined = new List<BacktestEquityCurvePoint>();
        decimal peak = legs.Sum(l => l.InitialCapital);

        foreach (var time in times)
        {
            decimal equity = 0m;
            foreach (var leg in legs)
            {
                var point = leg.Curve.LastOrDefault(p => string.CompareOrdinal(p.TimeUtc, time) <= 0);
                if (point is not null)
                {
                    lastByLeg[leg.Label] = point.EquityTwd;
                }

                equity += lastByLeg[leg.Label];
            }

            peak = Math.Max(peak, equity);
            var dd = peak - equity;
            combined.Add(new BacktestEquityCurvePoint
            {
                TimeUtc = time,
                EquityTwd = equity,
                PeakEquityTwd = peak,
                DrawdownTwd = dd > 0m ? -dd : 0m,
                DrawdownPercent = peak > 0m ? (double)(dd / peak) * 100d : 0d,
            });
        }

        return combined;
    }

    internal static double[][] BuildCorrelationMatrix(
        IReadOnlyList<PortfolioLegBacktestResult> legs,
        string[] labels)
    {
        var n = labels.Length;
        var matrix = new double[n][];
        for (var i = 0; i < n; i++)
        {
            matrix[i] = new double[n];
        }

        var dailyReturns = legs.Select(l => DailyReturnsFromEquity(l.Report.EquityCurve, l.InitialCapitalTwd)).ToList();
        for (var i = 0; i < n; i++)
        {
            matrix[i][i] = 1d;
            for (var j = i + 1; j < n; j++)
            {
                var c = Pearson(dailyReturns[i], dailyReturns[j]);
                matrix[i][j] = c;
                matrix[j][i] = c;
            }
        }

        return matrix;
    }

    private static Dictionary<string, double> DailyReturnsFromEquity(
        IReadOnlyList<BacktestEquityCurvePoint> curve,
        decimal initialCapital)
    {
        var byDay = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        decimal last = initialCapital;
        foreach (var point in curve.OrderBy(static p => p.TimeUtc, StringComparer.Ordinal))
        {
            var day = point.TimeUtc.Length >= 10 ? point.TimeUtc[..10] : point.TimeUtc;
            byDay[day] = point.EquityTwd;
        }

        var returns = new Dictionary<string, double>(StringComparer.Ordinal);
        decimal? prev = null;
        foreach (var (day, equity) in byDay)
        {
            if (prev is { } p && p != 0m)
            {
                returns[day] = (double)((equity - p) / p);
            }

            prev = equity;
        }

        return returns;
    }

    internal static double Pearson(IReadOnlyDictionary<string, double> a, IReadOnlyDictionary<string, double> b)
    {
        var keys = a.Keys.Intersect(b.Keys, StringComparer.Ordinal).ToList();
        if (keys.Count < 2)
        {
            return 0d;
        }

        var xs = keys.Select(k => a[k]).ToArray();
        var ys = keys.Select(k => b[k]).ToArray();
        var meanX = xs.Average();
        var meanY = ys.Average();
        double num = 0;
        double denX = 0;
        double denY = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            var dx = xs[i] - meanX;
            var dy = ys[i] - meanY;
            num += dx * dy;
            denX += dx * dx;
            denY += dy * dy;
        }

        if (denX == 0 || denY == 0)
        {
            return 0d;
        }

        return num / Math.Sqrt(denX * denY);
    }

    private static List<double> DailyEquityReturns(IReadOnlyList<BacktestEquityCurvePoint> equity)
    {
        if (equity.Count < 2)
        {
            return [];
        }

        var byDay = new SortedDictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var point in equity.OrderBy(static p => p.TimeUtc, StringComparer.Ordinal))
        {
            var day = point.TimeUtc.Length >= 10 ? point.TimeUtc[..10] : point.TimeUtc;
            byDay[day] = point.EquityTwd;
        }

        var returns = new List<double>();
        decimal? prev = null;
        foreach (var equityValue in byDay.Values)
        {
            if (prev is { } p && p != 0m)
            {
                returns.Add((double)((equityValue - p) / p));
            }

            prev = equityValue;
        }

        return returns;
    }

    private static double ComputeDailySharpe(IReadOnlyList<BacktestEquityCurvePoint> equity)
    {
        var returns = DailyEquityReturns(equity);
        if (returns.Count < 2)
        {
            return 0d;
        }

        var mean = returns.Average();
        var variance = returns.Sum(r => (r - mean) * (r - mean)) / (returns.Count - 1);
        var std = Math.Sqrt(variance);
        return std == 0d ? 0d : mean / std * Math.Sqrt(252d);
    }

    private static double ComputeDailySortino(IReadOnlyList<BacktestEquityCurvePoint> equity)
    {
        var returns = DailyEquityReturns(equity);
        if (returns.Count < 2)
        {
            return 0d;
        }

        var mean = returns.Average();
        var downside = returns.Where(static r => r < 0).Select(static r => r * r).ToArray();
        if (downside.Length == 0)
        {
            return mean > 0 ? double.PositiveInfinity : 0d;
        }

        var downsideDev = Math.Sqrt(downside.Average());
        if (downsideDev < 1e-12)
        {
            return mean > 0 ? double.PositiveInfinity : 0d;
        }

        return mean / downsideDev * Math.Sqrt(252d);
    }
}