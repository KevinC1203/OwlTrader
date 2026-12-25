namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.Portfolio;
using QuantTrading.Backtest.Reporting;
using QuantTrading.Domain;

public sealed class PortfolioBacktestServiceTests
{
    [Fact]
    public void REQ_Portfolio_AC01_CombinedEquitySumsLegs()
    {
        var legs = new List<(string Label, decimal InitialCapital, List<BacktestEquityCurvePoint> Curve)>
        {
            ("A", 1_000_000m, [
                Point("2025-01-01T00:00:00Z", 1_000_000m, 1_000_000m),
                Point("2025-01-02T00:00:00Z", 1_010_000m, 1_010_000m),
            ]),
            ("B", 500_000m, [
                Point("2025-01-01T00:00:00Z", 500_000m, 500_000m),
                Point("2025-01-02T00:00:00Z", 495_000m, 500_000m),
            ]),
        };

        var merged = PortfolioBacktestService.MergeEquityCurves(legs);
        Assert.Equal(2, merged.Count);
        Assert.Equal(1_500_000m, merged[0].EquityTwd);
        Assert.Equal(1_505_000m, merged[1].EquityTwd);
    }

    [Fact]
    public void REQ_Portfolio_AC02_CorrelationMatrix_IdentityOnSelf()
    {
        var a = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["2025-01-02"] = 0.01,
            ["2025-01-03"] = -0.02,
            ["2025-01-04"] = 0.015,
        };
        var b = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["2025-01-02"] = 0.01,
            ["2025-01-03"] = -0.02,
            ["2025-01-04"] = 0.015,
        };
        Assert.Equal(1d, PortfolioBacktestService.Pearson(a, b), 6);
    }

    [Fact]
    public void REQ_Portfolio_AC03_UncorrelatedLegs_ReduceCombinedDrawdown()
    {
        var legUp = new List<BacktestEquityCurvePoint>
        {
            Point("2025-01-01T00:00:00Z", 1_000_000m, 1_000_000m),
            Point("2025-01-02T00:00:00Z", 1_050_000m, 1_050_000m),
            Point("2025-01-03T00:00:00Z", 1_040_000m, 1_050_000m),
        };
        var legDown = new List<BacktestEquityCurvePoint>
        {
            Point("2025-01-01T00:00:00Z", 1_000_000m, 1_000_000m),
            Point("2025-01-02T00:00:00Z", 950_000m, 1_000_000m),
            Point("2025-01-03T00:00:00Z", 960_000m, 1_000_000m),
        };

        var combined = PortfolioBacktestService.MergeEquityCurves([
            ("up", 1_000_000m, legUp),
            ("down", 1_000_000m, legDown),
        ]);
        var combinedMaxDd = combined.Max(p => -p.DrawdownTwd);
        var singleMaxDd = legUp.Max(p => -p.DrawdownTwd);
        Assert.True(combinedMaxDd < singleMaxDd);
    }

    [Fact]
    public void REQ_Portfolio_AC04_Combine_PopulatesAllSummaryFields()
    {
        var legA = BuildLeg(
            "A",
            1_000_000m,
            [
                Trade("2025-01-02T12:00:00Z", 10_000m, 100m, 20m, 3),
                Trade("2025-01-05T12:00:00Z", -4_000m, 80m, 30m, 2),
            ],
            [
                Point("2025-01-01T00:00:00Z", 1_000_000m, 1_000_000m),
                Point("2025-01-02T23:59:59Z", 1_010_000m, 1_010_000m),
                Point("2025-01-05T23:59:59Z", 1_006_000m, 1_010_000m),
            ]);

        var legB = BuildLeg(
            "B",
            500_000m,
            [
                Trade("2025-01-03T12:00:00Z", 2_000m, 50m, 10m, 4),
                Trade("2025-01-06T12:00:00Z", 1_000m, 40m, 5m, 1),
            ],
            [
                Point("2025-01-01T00:00:00Z", 500_000m, 500_000m),
                Point("2025-01-03T23:59:59Z", 502_000m, 502_000m),
                Point("2025-01-06T23:59:59Z", 503_000m, 503_000m),
            ]);

        var report = PortfolioBacktestService.Combine([legA, legB]);
        var s = report.PortfolioSummary;

        Assert.Equal(9_000m, s.TotalNetProfitTwd);
        Assert.Equal(13_000m, s.GrossProfitTwd);
        Assert.Equal(-4_000m, s.GrossLossTwd);
        Assert.Equal(4, s.TotalTrades);
        Assert.Equal(3, s.WinningTrades);
        Assert.Equal(1, s.LosingTrades);
        Assert.Equal(0, s.EvenTrades);
        Assert.Equal(75d, s.WinRatePercent, 3);
        Assert.Equal(2_250m, s.AvgTradeNetProfitTwd);
        Assert.Equal(13_000m / 3m, s.AvgWinningTradeTwd);
        Assert.Equal(-4_000m, s.AvgLosingTradeTwd);
        Assert.Equal((double)(13_000m / 3m / 4_000m), s.PayoffRatio, 3);
        Assert.Equal(10_000m, s.LargestWinningTradeTwd);
        Assert.Equal(-4_000m, s.LargestLosingTradeTwd);
        Assert.Equal(2, s.MaxConsecutiveWinners);
        Assert.Equal(1, s.MaxConsecutiveLosers);
        Assert.Equal(270m, s.TotalCommissionTwd);
        Assert.Equal(65m, s.TotalSlippageTwd);
        Assert.Equal(2.5d, s.AvgBarsInTrade, 3);
        Assert.True(s.MaxDrawdownTwd > 0m);
        Assert.True(s.SharpeRatio != 0d);
        Assert.True(s.SortinoRatio != 0d);
        Assert.True(s.ReturnOnMaxDrawdown > 0d);
    }

    private static PortfolioLegBacktestResult BuildLeg(
        string label,
        decimal initialCapital,
        IReadOnlyList<BacktestRoundTripTradeRow> trades,
        List<BacktestEquityCurvePoint> equity)
    {
        var report = new BacktestPerformanceReport
        {
            EquityCurve = equity,
            TradeList = trades.ToList(),
            All = new BacktestPerformanceSummaryBucket
            {
                TotalNetProfitTwd = trades.Sum(static t => t.NetProfitTwd),
                TotalTrades = trades.Count,
            },
            Header = new BacktestReportHeader
            {
                PointValueTwd = 200m,
                SlippagePerUnit = 50m,
            },
        };

        return new PortfolioLegBacktestResult(label, "probe", initialCapital, report, Array.Empty<Bar>());
    }

    private static BacktestRoundTripTradeRow Trade(
        string exitUtc,
        decimal net,
        decimal commission,
        decimal slippage,
        int barsHeld) =>
        new()
        {
            ExitTimeUtc = exitUtc,
            NetProfitTwd = net,
            CommissionTwd = commission,
            SlippageTwd = slippage,
            BarsHeld = barsHeld,
        };

    private static BacktestEquityCurvePoint Point(string time, decimal equity, decimal peak) =>
        new()
        {
            TimeUtc = time,
            EquityTwd = equity,
            PeakEquityTwd = peak,
            DrawdownTwd = equity - peak,
            DrawdownPercent = peak > 0 ? (double)((peak - equity) / peak) * 100d : 0d,
        };
}