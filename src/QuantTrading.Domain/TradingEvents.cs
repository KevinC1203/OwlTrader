namespace QuantTrading.Domain;

public interface ITradingEvent
{
    EventId EventId { get; }

    long SequenceNumber { get; }

    long EventTimestampNs { get; }

    long ReceiveTimestampNs { get; }
}

public interface ICoreTradingEvent : ITradingEvent
{
    Guid? CorrelationId { get; }

    Guid? CausationId { get; }

    string Source { get; }

    int SchemaVersion { get; }
}

public sealed record EventEnvelope
{
    public required EventId EventId { get; init; }

    public long SequenceNumber { get; init; }

    public required long EventTimestampNs { get; init; }

    public required long ReceiveTimestampNs { get; init; }

    public Guid? CorrelationId { get; init; }

    public Guid? CausationId { get; init; }

    public required string Source { get; init; }

    public int SchemaVersion { get; init; } = 1;
}

public sealed record OrderEvent : ICoreTradingEvent
{
    public required EventEnvelope Envelope { get; init; }

    public required OrderEventKind Kind { get; init; }

    public required Order Order { get; init; }

    public Fill? Fill { get; init; }

    public string? Reason { get; init; }

    public EventId EventId => Envelope.EventId;

    public long SequenceNumber => Envelope.SequenceNumber;

    public long EventTimestampNs => Envelope.EventTimestampNs;

    public long ReceiveTimestampNs => Envelope.ReceiveTimestampNs;

    public Guid? CorrelationId => Envelope.CorrelationId;

    public Guid? CausationId => Envelope.CausationId;

    public string Source => Envelope.Source;

    public int SchemaVersion => Envelope.SchemaVersion;
}

public sealed record PositionEvent : ICoreTradingEvent
{
    public required EventEnvelope Envelope { get; init; }

    public required PositionEventKind Kind { get; init; }

    public required Position Position { get; init; }

    public EventId EventId => Envelope.EventId;

    public long SequenceNumber => Envelope.SequenceNumber;

    public long EventTimestampNs => Envelope.EventTimestampNs;

    public long ReceiveTimestampNs => Envelope.ReceiveTimestampNs;

    public Guid? CorrelationId => Envelope.CorrelationId;

    public Guid? CausationId => Envelope.CausationId;

    public string Source => Envelope.Source;

    public int SchemaVersion => Envelope.SchemaVersion;
}

public abstract record MarketDataEvent : ICoreTradingEvent
{
    public required EventEnvelope Envelope { get; init; }

    public required MarketDataEventKind Kind { get; init; }

    public EventId EventId => Envelope.EventId;

    public long SequenceNumber => Envelope.SequenceNumber;

    public long EventTimestampNs => Envelope.EventTimestampNs;

    public long ReceiveTimestampNs => Envelope.ReceiveTimestampNs;

    public Guid? CorrelationId => Envelope.CorrelationId;

    public Guid? CausationId => Envelope.CausationId;

    public string Source => Envelope.Source;

    public int SchemaVersion => Envelope.SchemaVersion;
}

public sealed record QuoteMarketDataEvent : MarketDataEvent
{
    public required QuoteTick Quote { get; init; }
}

public sealed record TradeMarketDataEvent : MarketDataEvent
{
    public required TradeTick Trade { get; init; }
}

public sealed record BarMarketDataEvent : MarketDataEvent
{
    public required Bar Bar { get; init; }
}