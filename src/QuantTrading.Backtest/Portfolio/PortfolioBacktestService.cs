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

        var allTrades = legs.SelectMany(l => l.Report.TradeList).ToList();
        var portfolioInitial = legs.Sum(l => l.InitialCapitalTwd);
        var portfolioSummary = BacktestPerformanceReportCalculator.ComputeAllClosedTradeSummary(
            new BarModeBacktestResult
            {
                Fills = [],
                RealizedPnL = legs.Sum(l => l.Report.All.TotalNetProfitTwd),
                TotalFees = legs.Sum(l => l.Report.All.TotalCommissionTwd),
                Warnings = [],
            },
            legs[0].Data1,
            portfolioInitial,
            legs[0].Report.Header.PointValueTwd,
            legs[0].Report.Header.SlippagePerUnit);

        portfolioSummary = new BacktestPerformanceSummaryBucket
        {
            TotalNetProfitTwd = legs.Sum(l => l.Report.All.TotalNetProfitTwd),
            GrossProfitTwd = legs.Sum(l => l.Report.All.GrossProfitTwd),
            GrossLossTwd = legs.Sum(l => l.Report.All.GrossLossTwd),
            ProfitFactor = ComputePortfolioProfitFactor(legs),
            TotalTrades = legs.Sum(l => l.Report.All.TotalTrades),
            WinningTrades = legs.Sum(l => l.Report.All.WinningTrades),
            LosingTrades = legs.Sum(l => l.Report.All.LosingTrades),
            EvenTrades = legs.Sum(l => l.Report.All.EvenTrades),
            WinRatePercent = WeightedWinRate(legs),
            MaxDrawdownTwd = combinedEquity.Count == 0 ? 0m : combinedEquity.Max(static p => -p.DrawdownTwd),
            MaxDrawdownPercent = combinedEquity.Count == 0
                ? 0d
                : combinedEquity.Max(static p => p.DrawdownPercent),
            ReturnOnMaxDrawdown = ComputeRomad(legs.Sum(l => l.Report.All.TotalNetProfitTwd), combinedEquity),
            SharpeRatio = ComputeDailySharpe(combinedEquity),
            TotalCommissionTwd = legs.Sum(l => l.Report.All.TotalCommissionTwd),
        };

        var totalNet = legs.Sum(l => l.Report.All.TotalNetProfitTwd);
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
        _ = allTrades;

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

    private static double ComputePortfolioProfitFactor(IReadOnlyList<PortfolioLegBacktestResult> legs)
    {
        var gp = legs.Sum(l => l.Report.All.GrossProfitTwd);
        var gl = legs.Sum(l => l.Report.All.GrossLossTwd);
        if (gl == 0m)
        {
            return gp > 0m ? double.PositiveInfinity : 0d;
        }

        return (double)(gp / Math.Abs(gl));
    }

    private static double WeightedWinRate(IReadOnlyList<PortfolioLegBacktestResult> legs)
    {
        var trades = legs.Sum(l => l.Report.All.TotalTrades);
        if (trades == 0)
        {
            return 0d;
        }

        var wins = legs.Sum(l => l.Report.All.WinningTrades);
        return (double)wins / trades * 100d;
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

    private static double ComputeDailySharpe(IReadOnlyList<BacktestEquityCurvePoint> equity)
    {
        if (equity.Count < 3)
        {
            return 0d;
        }

        var ordered = equity.OrderBy(static p => p.TimeUtc, StringComparer.Ordinal).ToList();
        var returns = new List<double>();
        for (var i = 1; i < ordered.Count; i++)
        {
            var prev = ordered[i - 1].EquityTwd;
            if (prev == 0m)
            {
                continue;
            }

            returns.Add((double)((ordered[i].EquityTwd - prev) / prev));
        }

        if (returns.Count < 2)
        {
            return 0d;
        }

        var mean = returns.Average();
        var variance = returns.Sum(r => (r - mean) * (r - mean)) / (returns.Count - 1);
        var std = Math.Sqrt(variance);
        return std == 0d ? 0d : mean / std * Math.Sqrt(252d);
    }
}