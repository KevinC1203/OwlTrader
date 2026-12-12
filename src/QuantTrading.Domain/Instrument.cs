namespace QuantTrading.Domain;

/// <summary>Tradable contract metadata (see <c>docs/DOMAIN_MODEL.md</c> §3).</summary>
public sealed record Instrument
{
    public required InstrumentId Id { get; init; }

    public required string Symbol { get; init; }

    public required VenueId Venue { get; init; }

    public required AssetClass AssetClass { get; init; }

    public required string Currency { get; init; }

    public required int PricePrecision { get; init; }

    public required int QuantityPrecision { get; init; }

    public required Price TickSize { get; init; }

    public required decimal ContractMultiplier { get; init; }

    public required Quantity MinimumOrderQuantity { get; init; }

    public DateOnly? ExpiryDate { get; init; }

    public required TradingCalendarId TradingCalendarId { get; init; }

    public required bool IsTradable { get; init; }

    public bool IsContinuousSynthetic { get; init; }

    public string? SettlementType { get; init; }

    public string? MarginScheduleId { get; init; }

    public string? ProductFamily { get; init; }

    public InstrumentId? UnderlyingInstrumentId { get; init; }
}