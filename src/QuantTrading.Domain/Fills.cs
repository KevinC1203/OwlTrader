namespace QuantTrading.Domain;

public sealed record Fill
{
    public required FillId FillId { get; init; }

    public required OrderId OrderId { get; init; }

    public required InstrumentId InstrumentId { get; init; }

    public required Price Price { get; init; }

    public required Quantity Quantity { get; init; }

    public required OrderSide Side { get; init; }

    public required Money Commission { get; init; }

    public required string Currency { get; init; }

    public required UtcNanoseconds EventTimestamp { get; init; }

    public required UtcNanoseconds ReceiveTimestamp { get; init; }

    public string? VenueExecutionId { get; init; }

    public LiquidityFlag? LiquidityFlag { get; init; }
}