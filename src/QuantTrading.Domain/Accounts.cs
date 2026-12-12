namespace QuantTrading.Domain;

public sealed record AccountSnapshot
{
    public required AccountId AccountId { get; init; }

    public required string Currency { get; init; }

    public required Money CashBalance { get; init; }

    public required Money Equity { get; init; }

    public required Money AvailableMargin { get; init; }

    public required Money UsedMargin { get; init; }

    public Money? MaintenanceMargin { get; init; }

    public Money? BuyingPower { get; init; }

    public required UtcNanoseconds SnapshotTimestamp { get; init; }

    public bool IsBrokerReported { get; init; } = true;
}