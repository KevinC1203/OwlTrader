namespace QuantTrading.Domain;

public sealed record TradingAccountBinding
{
    public required AccountId AccountId { get; init; }

    public required BrokerClientId ExecutionClientId { get; init; }

    public required BrokerClientId DataClientId { get; init; }

    public required string DisplayName { get; init; }

    public bool LiveTradingEnabled { get; init; } = true;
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