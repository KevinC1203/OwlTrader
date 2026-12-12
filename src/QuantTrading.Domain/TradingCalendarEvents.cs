namespace QuantTrading.Domain;

/// <summary>Published by the core when a session closes (ADR-009, REQ-002 STM-024).</summary>
public sealed record SessionEndedEvent
{
    public required TradingMarketType MarketType { get; init; }

    public required DateOnly TradingDate { get; init; }

    public required long EventTimestampNs { get; init; }
}