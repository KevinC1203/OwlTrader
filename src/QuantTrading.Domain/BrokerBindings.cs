namespace QuantTrading.Domain;

public sealed record TradingAccountBinding
{
    public required AccountId AccountId { get; init; }

    public required BrokerClientId ExecutionClientId { get; init; }

    public required BrokerClientId DataClientId { get; init; }

    public required string DisplayName { get; init; }

    public bool LiveTradingEnabled { get; init; } = true;

    /// <summary>Optional path to risk limits JSON (relative to accounts.json directory or absolute).</summary>
    public string? RiskLimitsRef { get; init; }

    /// <summary>When empty, defaults to Taiwan futures only.</summary>
    public IReadOnlyList<AssetClass> AllowedAssetClasses { get; init; } = [AssetClass.Future];

    public bool AllowsAssetClass(AssetClass assetClass) =>
        AllowedAssetClasses.Contains(assetClass);
}

public sealed record BrokerCapabilityDeclaration
{
    public required BrokerClientId ClientId { get; init; }

    public required string Adapter { get; init; }

    public required string Venue { get; init; }

    public required bool SupportsMarginQuery { get; init; }

    public required bool SupportsSequenceGapDetection { get; init; }

    public required int FilledHistoryMaxDays { get; init; }

    public required int ReportedOrderRatePerSecond { get; init; }

    public required int ReportedAccountQueryRatePerSecond { get; init; }
}