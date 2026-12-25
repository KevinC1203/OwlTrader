namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.Portfolio;
using QuantTrading.Backtest.Reporting;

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