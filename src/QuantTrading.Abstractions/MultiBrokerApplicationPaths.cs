namespace QuantTrading.Abstractions;

public sealed record MultiBrokerApplicationPaths
{
    public required string BrokersJsonPath { get; init; }

    public required string AccountsJsonPath { get; init; }

    public required string InstrumentsConfigPath { get; init; }

    public required string RiskLimitsPath { get; init; }

    public required string HolidayCalendarPath { get; init; }

    public required string EventJournalDbPath { get; init; }
}