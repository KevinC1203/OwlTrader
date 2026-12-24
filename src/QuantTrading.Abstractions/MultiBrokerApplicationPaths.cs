namespace QuantTrading.Abstractions;

public sealed record MultiBrokerApplicationPaths
{
    public required string BrokersJsonPath { get; init; }

    public required string AccountsJsonPath { get; init; }

    public required string InstrumentsConfigPath { get; init; }

    public required string RiskLimitsPath { get; init; }

    public required string HolidayCalendarPath { get; init; }

    public required string EventJournalDbPath { get; init; }

    /// <summary>Read Fubon Neo login fields from environment variables for each non-example broker.</summary>
    public bool LoadFubonNeoCredentialsFromEnvironment { get; init; }

    /// <summary>When true, connect brokers and run position reconciliation before enabling trading.</summary>
    public bool RequireBrokerReconciliation { get; init; }

    /// <summary>When true, risk engine enforces margin queries (REQ-011).</summary>
    public bool MarginCheckEnabled { get; init; }
}