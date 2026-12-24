namespace QuantTrading.Backtest.Optimization;

public enum OptimizationMethod
{
    Exhaustive,
    Genetic,
}

public enum OptimizationObjective
{
    NetProfit,
    SharpeRatio,
    ProfitFactor,
    ReturnOverMaxDrawdown,
    WinRate,
}

public sealed record OptimizationParameterRangeSpec(
    string Name,
    bool Enabled,
    string Start,
    string End,
    string Step);

public sealed record GeneticAlgorithmSettings
{
    public int PopulationSize { get; init; } = 30;

    public int Generations { get; init; } = 20;

    public double CrossoverRate { get; init; } = 0.8;

    public double MutationRate { get; init; } = 0.15;

    public int ElitismCount { get; init; } = 2;

    public int? Seed { get; init; }
}

public enum WalkForwardUnit
{
    Bars,
    Days,
    Percent,
}

public sealed record WalkForwardSettings
{
    public bool Enabled { get; init; }

    public int InSampleSize { get; init; }

    public int OutOfSampleSize { get; init; }

    public WalkForwardUnit Unit { get; init; } = WalkForwardUnit.Bars;

    public bool Anchored { get; init; }
}

public sealed record BarModeOptimizationRequest
{
    public required OptimizationMethod Method { get; init; }

    public int MaxCombinations { get; init; } = 5_000;

    public GeneticAlgorithmSettings Genetic { get; init; } = new();

    public WalkForwardSettings WalkForward { get; init; } = new();

    public required IReadOnlyList<OptimizationParameterRangeSpec> ParameterRanges { get; init; }

    public OptimizationObjective Objective { get; init; } = OptimizationObjective.NetProfit;

    public int MinTrades { get; init; }

    public int TopN { get; init; } = 10;
}

public sealed record BarModeOptimizationResultRow
{
    public required int Rank { get; init; }

    public required IReadOnlyDictionary<string, string> Parameters { get; init; }

    public required decimal NetProfit { get; init; }

    public required decimal TotalFees { get; init; }

    public required int TradeCount { get; init; }

    public required double WinRate { get; init; }

    public required double ProfitFactor { get; init; }

    public required decimal MaxDrawdown { get; init; }

    public required double SharpeRatio { get; init; }

    public required double ReturnOverMaxDrawdown { get; init; }

    public required double ObjectiveScore { get; init; }
}

public sealed record WalkForwardWindowResult(
    int Index,
    int IsStart,
    int IsEnd,
    int OosStart,
    int OosEnd,
    IReadOnlyDictionary<string, string> BestParameters,
    decimal IsNetProfit,
    decimal OosNetProfit,
    int OosTradeCount,
    double OosWinRate,
    decimal OosMaxDrawdown);

public sealed record BarModeOptimizationRunResult
{
    public long TotalCombinations { get; init; }

    public int EvaluatedCombinations { get; init; }

    public long ElapsedMs { get; init; }

    public required IReadOnlyList<BarModeOptimizationResultRow> Results { get; init; }

    public WalkForwardSummary? WalkForward { get; init; }
}

public sealed record WalkForwardSummary
{
    public required IReadOnlyList<WalkForwardWindowResult> Windows { get; init; }

    public decimal CombinedOosNetProfit { get; init; }

    public int CombinedOosTrades { get; init; }

    public decimal CombinedOosMaxDrawdown { get; init; }

    public double EfficiencyRatio { get; init; }
}