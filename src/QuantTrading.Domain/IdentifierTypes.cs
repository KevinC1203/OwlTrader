namespace QuantTrading.Domain;

public readonly record struct InstrumentId
{
    public string Value { get; }

    public InstrumentId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct StrategyId
{
    public string Value { get; }

    public StrategyId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct AccountId
{
    public string Value { get; }

    public AccountId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

/// <summary>REQ-011 execution/data clientId within one live host.</summary>
public readonly record struct BrokerClientId
{
    public string Value { get; }

    public BrokerClientId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct VenueId
{
    public string Value { get; }

    public VenueId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct OrderId
{
    public string Value { get; }

    public OrderId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct ClientOrderId
{
    public string Value { get; }

    public ClientOrderId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct FillId
{
    public string Value { get; }

    public FillId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct PositionId
{
    public string Value { get; }

    public PositionId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct ContinuousInstrumentId
{
    public string Value { get; }

    public ContinuousInstrumentId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct TradingCalendarId
{
    public string Value { get; }

    public TradingCalendarId(string value) => Value = DomainGuard.RequireNonWhitespace(value, nameof(value));

    public override string ToString() => Value;
}

public readonly record struct EventId
{
    public Guid Value { get; }

    public EventId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("EventId cannot be empty.", nameof(value));
        }

        Value = value;
    }

    public static EventId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}

/// <summary>UTC time in nanoseconds since Unix epoch.</summary>
public readonly record struct UtcNanoseconds
{
    public long Value { get; }

    public UtcNanoseconds(long value) => Value = value;
}