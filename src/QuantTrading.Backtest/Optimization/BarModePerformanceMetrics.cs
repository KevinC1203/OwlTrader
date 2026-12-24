namespace QuantTrading.Backtest.Optimization;

using QuantTrading.Backtest.BarMode;
using QuantTrading.Backtest.Reporting;
using QuantTrading.Domain;

public sealed record BarModePerformanceMetrics(
    decimal NetProfit,
    decimal TotalFees,
    int TradeCount,
    double WinRate,
    double ProfitFactor,
    decimal MaxDrawdown,
    double SharpeRatio,
    double ReturnOverMaxDrawdown);

public static class BarModePerformanceAnalyzer
{
    public static BarModePerformanceMetrics Analyze(
        BarModeBacktestResult result,
        decimal initialCapital,
        decimal pointValueTwd,
        IReadOnlyList<Bar> data1,
        decimal slippagePerUnit)
    {
        var summary = BacktestPerformanceReportCalculator.ComputeAllClosedTradeSummary(
            result,
            data1,
            initialCapital,
            pointValueTwd,
            slippagePerUnit);

        return new BarModePerformanceMetrics(
            summary.TotalNetProfitTwd,
            summary.TotalCommissionTwd,
            summary.TotalTrades,
            summary.WinRatePercent / 100d,
            summary.ProfitFactor,
            summary.MaxDrawdownTwd,
            summary.SharpeRatio,
            summary.ReturnOnMaxDrawdown);
    }

    public static double ObjectiveScore(BarModePerformanceMetrics metrics, OptimizationObjective objective) =>
        objective switch
        {
            OptimizationObjective.NetProfit => (double)metrics.NetProfit,
            OptimizationObjective.SharpeRatio => metrics.SharpeRatio,
            OptimizationObjective.ProfitFactor => metrics.ProfitFactor,
            OptimizationObjective.ReturnOverMaxDrawdown => metrics.ReturnOverMaxDrawdown,
            OptimizationObjective.WinRate => metrics.WinRate,
            _ => (double)metrics.NetProfit,
        };

    internal static decimal ComputeMaxDrawdown(
        IReadOnlyList<Fill> fills,
        decimal initialCapital,
        decimal pointValueTwd,
        decimal slippagePerUnit,
        IReadOnlyList<Bar> data1)
    {
        var result = new BarModeBacktestResult
        {
            Fills = fills,
            RealizedPnL = 0m,
            TotalFees = fills.Sum(static f => f.Commission.Value),
            Warnings = [],
        };

        return BacktestPerformanceReportCalculator.ComputeAllClosedTradeSummary(
            result,
            data1,
            initialCapital,
            pointValueTwd,
            slippagePerUnit).MaxDrawdownTwd;
    }
}