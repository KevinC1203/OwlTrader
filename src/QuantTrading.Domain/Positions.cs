namespace QuantTrading.Domain;

public sealed record Position
{
    public required PositionId PositionId { get; init; }

    public required AccountId AccountId { get; init; }

    public required InstrumentId InstrumentId { get; init; }

    public PositionSide Side { get; init; }

    public required Quantity Quantity { get; init; }

    public required Price AverageEntryPrice { get; init; }

    public required Money RealizedPnL { get; init; }

    public required Money UnrealizedPnL { get; init; }

    public required Money Fees { get; init; }

    public required UtcNanoseconds LastUpdatedTimestamp { get; init; }
}