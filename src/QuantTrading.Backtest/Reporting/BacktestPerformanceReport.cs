namespace QuantTrading.Backtest.Reporting;

public sealed class BacktestPerformanceReport
{
    public BacktestReportHeader Header { get; set; } = new();

    public BacktestPerformanceSummaryBucket All { get; set; } = new();

    public BacktestPerformanceSummaryBucket Long { get; set; } = new();

    public BacktestPerformanceSummaryBucket Short { get; set; } = new();

    public List<BacktestRoundTripTradeRow> TradeList { get; set; } = [];

    public List<BacktestEquityCurvePoint> EquityCurve { get; set; } = [];

    public List<BacktestPeriodReturnRow> MonthlyReturns { get; set; } = [];

    public List<BacktestPeriodReturnRow> AnnualReturns { get; set; } = [];
}

public sealed class BacktestReportHeader
{
    public string StrategyDisplayName { get; set; } = string.Empty;

    public string StrategyId { get; set; } = string.Empty;

    public string InstrumentId { get; set; } = string.Empty;

    public string BarType { get; set; } = string.Empty;

    public string Session { get; set; } = string.Empty;

    public string? StartDateTaipei { get; set; }

    public string? EndDateTaipei { get; set; }

    public decimal PointValueTwd { get; set; }

    public decimal CommissionPerUnit { get; set; }

    public decimal SlippagePerUnit { get; set; }

    public decimal InitialCapitalTwd { get; set; }

    public string GeneratedAtUtc { get; set; } = string.Empty;
}

public sealed class BacktestPerformanceSummaryBucket
{
    public decimal TotalNetProfitTwd { get; set; }

    public decimal GrossProfitTwd { get; set; }

    public decimal GrossLossTwd { get; set; }

    public double ProfitFactor { get; set; }

    public int TotalTrades { get; set; }

    public int WinningTrades { get; set; }

    public int LosingTrades { get; set; }

    public int EvenTrades { get; set; }

    public double WinRatePercent { get; set; }

    public decimal AvgTradeNetProfitTwd { get; set; }

    public decimal AvgWinningTradeTwd { get; set; }

    public decimal AvgLosingTradeTwd { get; set; }

    public double PayoffRatio { get; set; }

    public decimal LargestWinningTradeTwd { get; set; }

    public decimal LargestLosingTradeTwd { get; set; }

    public int MaxConsecutiveWinners { get; set; }

    public int MaxConsecutiveLosers { get; set; }

    public decimal MaxDrawdownTwd { get; set; }

    public double MaxDrawdownPercent { get; set; }

    public double ReturnOnMaxDrawdown { get; set; }

    public double SharpeRatio { get; set; }

    public double SortinoRatio { get; set; }

    public decimal TotalCommissionTwd { get; set; }

    public decimal TotalSlippageTwd { get; set; }

    public double AvgBarsInTrade { get; set; }
}

public sealed class BacktestRoundTripTradeRow
{
    public int TradeNumber { get; set; }

    public string Direction { get; set; } = "Long";

    public string EntryTimeUtc { get; set; } = string.Empty;

    public decimal EntryPrice { get; set; }

    public string ExitTimeUtc { get; set; } = string.Empty;

    public decimal ExitPrice { get; set; }

    public int Quantity { get; set; }

    public decimal PointsPnL { get; set; }

    public decimal CommissionTwd { get; set; }

    public decimal SlippageTwd { get; set; }

    public decimal NetProfitTwd { get; set; }

    public decimal CumulativeNetProfitTwd { get; set; }

    public int BarsHeld { get; set; }

    public string EntrySignal { get; set; } = string.Empty;

    public string ExitSignal { get; set; } = string.Empty;
}

public sealed class BacktestEquityCurvePoint
{
    public string TimeUtc { get; set; } = string.Empty;

    public decimal EquityTwd { get; set; }

    public decimal PeakEquityTwd { get; set; }

    public decimal DrawdownTwd { get; set; }

    public double DrawdownPercent { get; set; }
}

public sealed class BacktestPeriodReturnRow
{
    public string Period { get; set; } = string.Empty;

    public decimal NetProfitTwd { get; set; }

    public int Trades { get; set; }

    public int WinningTrades { get; set; }

    public double WinRatePercent { get; set; }

    public decimal MaxDrawdownTwd { get; set; }

    public decimal CumulativeNetProfitTwd { get; set; }
}