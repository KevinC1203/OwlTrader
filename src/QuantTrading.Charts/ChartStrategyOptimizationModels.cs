namespace QuantTrading.Charts;

using QuantTrading.Backtest.Optimization;

public sealed class ChartStrategyOptimizeApiRequest
{
    public string Method { get; set; } = "exhaustive";

    public int MaxCombinations { get; set; } = 5_000;

    public ChartGeneticAlgorithmApiSettings Genetic { get; set; } = new();

    public ChartWalkForwardApiSettings WalkForward { get; set; } = new();

    public List<ChartOptimizationParameterRangeApiRow> ParameterRanges { get; set; } = [];

    public string Objective { get; set; } = "netProfit";

    public int MinTrades { get; set; }

    public int TopN { get; set; } = 10;
}

public sealed class ChartGeneticAlgorithmApiSettings
{
    public int PopulationSize { get; set; } = 30;

    public int Generations { get; set; } = 20;

    public double CrossoverRate { get; set; } = 0.8;

    public double MutationRate { get; set; } = 0.15;

    public int ElitismCount { get; set; } = 2;

    public int? Seed { get; set; }
}

public sealed class ChartWalkForwardApiSettings
{
    public bool Enabled { get; set; }

    public int InSampleSize { get; set; } = 200;

    public int OutOfSampleSize { get; set; } = 50;

    public string Unit { get; set; } = "bars";

    public bool Anchored { get; set; }
}

public sealed class ChartOptimizationParameterRangeApiRow
{
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public string Start { get; set; } = string.Empty;

    public string End { get; set; } = string.Empty;

    public string Step { get; set; } = "1";
}

internal static class ChartStrategyOptimizationMapper
{
    public static BarModeOptimizationRequest ToDomain(ChartStrategyOptimizeApiRequest request) =>
        new()
        {
            Method = ParseMethod(request.Method),
            MaxCombinations = request.MaxCombinations,
            Genetic = new GeneticAlgorithmSettings
            {
                PopulationSize = request.Genetic.PopulationSize,
                Generations = request.Genetic.Generations,
                CrossoverRate = request.Genetic.CrossoverRate,
                MutationRate = request.Genetic.MutationRate,
                ElitismCount = request.Genetic.ElitismCount,
                Seed = request.Genetic.Seed,
            },
            WalkForward = new WalkForwardSettings
            {
                Enabled = request.WalkForward.Enabled,
                InSampleSize = request.WalkForward.InSampleSize,
                OutOfSampleSize = request.WalkForward.OutOfSampleSize,
                Unit = ParseWalkForwardUnit(request.WalkForward.Unit),
                Anchored = request.WalkForward.Anchored,
            },
            ParameterRanges = request.ParameterRanges
                .Select(static r => new OptimizationParameterRangeSpec(r.Name, r.Enabled, r.Start, r.End, r.Step))
                .ToList(),
            Objective = ParseObjective(request.Objective),
            MinTrades = request.MinTrades,
            TopN = request.TopN,
        };

    private static OptimizationMethod ParseMethod(string method) =>
        string.Equals(method, "genetic", StringComparison.OrdinalIgnoreCase)
            ? OptimizationMethod.Genetic
            : OptimizationMethod.Exhaustive;

    private static OptimizationObjective ParseObjective(string objective) =>
        objective.ToLowerInvariant() switch
        {
            "sharperatio" or "sharpe" => OptimizationObjective.SharpeRatio,
            "profitfactor" => OptimizationObjective.ProfitFactor,
            "returnovermaxdrawdown" or "romad" => OptimizationObjective.ReturnOverMaxDrawdown,
            "winrate" => OptimizationObjective.WinRate,
            _ => OptimizationObjective.NetProfit,
        };

    private static WalkForwardUnit ParseWalkForwardUnit(string unit) =>
        unit.ToLowerInvariant() switch
        {
            "days" => WalkForwardUnit.Days,
            "percent" => WalkForwardUnit.Percent,
            _ => WalkForwardUnit.Bars,
        };
}