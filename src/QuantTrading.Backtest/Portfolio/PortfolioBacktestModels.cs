namespace QuantTrading.Backtest.Portfolio;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.Reporting;
using QuantTrading.Domain;

public sealed class PortfolioBacktestLegRequest
{
    public string Label { get; set; } = string.Empty;

    public required string StrategyId { get; set; }

    public Dictionary<string, string> StrategyParameters { get; set; } = new(StringComparer.Ordinal);

    public required string InstrumentId { get; set; }

    public string BarType { get; set; } = "1m";

    public string Session { get; set; } = "all";

    public int MaxBarsBack { get; set; } = 50;

    public decimal CapitalAllocationTwd { get; set; } = 1_000_000m;

    public decimal CommissionPerUnit { get; set; }

    public decimal SlippagePerUnit { get; set; }

    public decimal PointValueTwd { get; set; } = 200m;

    public int LotSize { get; set; } = 1;

    public string? ExecutionInstrumentId { get; set; }

    public UtcNanoseconds StartInclusive { get; set; }

    public UtcNanoseconds EndExclusive { get; set; }
}

public sealed class PortfolioLegBreakdown
{
    public required string Label { get; set; }

    public required string StrategyId { get; set; }

    public decimal NetProfitTwd { get; set; }

    public int TotalTrades { get; set; }

    public double WinRatePercent { get; set; }

    public decimal MaxDrawdownTwd { get; set; }

    public double ContributionPercent { get; set; }
}

public sealed class PortfolioBacktestReport
{
    public List<BacktestEquityCurvePoint> CombinedEquityCurve { get; set; } = [];

    public List<BacktestEquityCurvePoint> CombinedDrawdownCurve { get; set; } = [];

    public BacktestPerformanceSummaryBucket PortfolioSummary { get; set; } = new();

    public List<PortfolioLegBreakdown> LegBreakdown { get; set; } = [];

    public string[] CorrelationLabels { get; set; } = [];

    public double[][] CorrelationMatrix { get; set; } = [];
}

public sealed record PortfolioLegBacktestResult(
    string Label,
    string StrategyId,
    decimal InitialCapitalTwd,
    BacktestPerformanceReport Report,
    IReadOnlyList<Bar> Data1);