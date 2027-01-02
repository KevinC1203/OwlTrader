namespace QuantTrading.Domain;

public readonly record struct BarType
{
    public string Value { get; }

    public BarType(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct OrderBookLevel(Price Price, Quantity Size);

public sealed record QuoteTick
{
    public required InstrumentId InstrumentId { get; init; }

    public required Price BidPrice { get; init; }

    public required Price AskPrice { get; init; }

    public required Quantity BidSize { get; init; }

    public required Quantity AskSize { get; init; }

    public IReadOnlyList<OrderBookLevel>? Bids { get; init; }

    public IReadOnlyList<OrderBookLevel>? Asks { get; init; }

    public required UtcNanoseconds EventTimestamp { get; init; }

    public required UtcNanoseconds ReceiveTimestamp { get; init; }

    public long? SourceSequence { get; init; }

    public long CoreSequence { get; init; }
}

public sealed record TradeTick
{
    public required InstrumentId InstrumentId { get; init; }

    public required Price Price { get; init; }

    public required Quantity Quantity { get; init; }

    public AggressorSide AggressorSide { get; init; }

    public required UtcNanoseconds EventTimestamp { get; init; }

    public required UtcNanoseconds ReceiveTimestamp { get; init; }

    public long? SourceSequence { get; init; }

    public long CoreSequence { get; init; }

    /// <summary>REQ-001: trial auctions must not affect bars or reference prices.</summary>
    public bool IsTrial { get; init; }
}

public sealed record Bar
{
    public required InstrumentId InstrumentId { get; init; }

    public required BarType BarType { get; init; }

    public required Price Open { get; init; }

    public required Price High { get; init; }

    public required Price Low { get; init; }

    public required Price Close { get; init; }

    public required Quantity Volume { get; init; }

    public required UtcNanoseconds StartTimestamp { get; init; }

    public required UtcNanoseconds EndTimestamp { get; init; }

    public required bool IsClosed { get; init; }

    public required string Source { get; init; }

    public long CoreSequence { get; init; }
}

public static class BarInvariants
{
    public static void Validate(Bar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        if (bar.EndTimestamp.Value <= bar.StartTimestamp.Value)
        {
            throw new ArgumentException("EndTimestamp must be greater than StartTimestamp.", nameof(bar));
        }

        if (bar.Volume.Value < 0)
        {
            throw new ArgumentException("Volume cannot be negative.", nameof(bar));
        }

        var maxOpenCloseLow = Math.Max(
            bar.Open.Value,
            Math.Max(bar.Close.Value, bar.Low.Value));
        if (bar.High.Value < maxOpenCloseLow)
        {
            throw new ArgumentException("High must be >= max(Open, Close, Low).", nameof(bar));
        }

        var minOpenCloseHigh = Math.Min(
            bar.Open.Value,
            Math.Min(bar.Close.Value, bar.High.Value));
        if (bar.Low.Value > minOpenCloseHigh)
        {
            throw new ArgumentException("Low must be <= min(Open, Close, High).", nameof(bar));
        }
    }
}