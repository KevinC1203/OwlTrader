namespace QuantTrading.Domain;

public sealed record BacktestRequest
{
    public required StrategyId StrategyId { get; init; }

    public required IReadOnlyDictionary<string, string> StrategyParameters { get; init; }

    public required IReadOnlyList<InstrumentId> Instruments { get; init; }

    public required IReadOnlyList<BarType> BarTypes { get; init; }

    public required UtcNanoseconds StartInclusive { get; init; }

    public required UtcNanoseconds EndExclusive { get; init; }

    public required Money InitialCapital { get; init; }

    public required string AccountCurrency { get; init; }

    public required string FeeModelConfiguration { get; init; }

    public required string SlippageModelConfiguration { get; init; }

    public required string FillModelConfiguration { get; init; }

    public RolloverPolicy? RolloverPolicy { get; init; }

    public string? ContractMappingVersion { get; init; }

    public int? RandomSeed { get; init; }

    public required string DataManifestVersion { get; init; }
}

public sealed record BacktestProgress
{
    public required UtcNanoseconds CurrentEventTime { get; init; }

    public required double FractionComplete { get; init; }

    public string? Phase { get; init; }
}

public sealed record BacktestResult
{
    public required BacktestRequest Request { get; init; }

    public required IReadOnlyList<Order> Orders { get; init; }

    public required IReadOnlyList<Fill> Fills { get; init; }

    public required Money TotalFees { get; init; }

    public required Money RealizedPnL { get; init; }

    public required string ReproducibilityManifest { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}