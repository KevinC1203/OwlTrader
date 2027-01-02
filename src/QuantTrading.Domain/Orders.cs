namespace QuantTrading.Domain;

/// <summary>Second leg of a native exchange-listed calendar spread order (REQ-014).</summary>
public sealed record OrderSpreadLeg(InstrumentId InstrumentId, OrderSide Side);

/// <summary>Strategy-facing order intent.</summary>
public sealed record OrderRequest
{
    public required InstrumentId InstrumentId { get; init; }

    public required OrderSide Side { get; init; }

    public required OrderType OrderType { get; init; }

    public required Quantity Quantity { get; init; }

    public Price? LimitPrice { get; init; }

    public TimeInForce TimeInForce { get; init; } = TimeInForce.Day;

    public required StrategyId StrategyId { get; init; }

    public AccountId? AccountId { get; init; }

    public required ClientOrderId ClientOrderId { get; init; }

    public OrderSpreadLeg? SecondLeg { get; init; }

    public bool IsSpreadOrder => SecondLeg is not null;

    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}

public sealed record Order
{
    public required OrderId OrderId { get; init; }

    public required ClientOrderId ClientOrderId { get; init; }

    public required InstrumentId InstrumentId { get; init; }

    public required OrderSide Side { get; init; }

    public required OrderType OrderType { get; init; }

    public required Quantity OriginalQuantity { get; init; }

    public required Quantity FilledQuantity { get; init; }

    public required Quantity LeavesQuantity { get; init; }

    public required Quantity ClosedQuantity { get; init; }

    public Price? LimitPrice { get; init; }

    public required TimeInForce TimeInForce { get; init; }

    public required OrderStatus Status { get; init; }

    public required StrategyId StrategyId { get; init; }

    public AccountId? AccountId { get; init; }

    public required UtcNanoseconds CreatedTimestamp { get; init; }

    public required UtcNanoseconds UpdatedTimestamp { get; init; }

    public string? VenueOrderId { get; init; }

    public string? RejectReason { get; init; }

    public OrderSpreadLeg? SecondLeg { get; init; }

    public bool IsSpreadOrder => SecondLeg is not null;

    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}

public static class OrderRequestValidation
{
    public static void ValidateShape(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Side is OrderSide.Unknown)
        {
            throw new ArgumentException("Order side is required.", nameof(request));
        }

        if (request.OrderType is OrderType.Unknown)
        {
            throw new ArgumentException("Order type is required.", nameof(request));
        }

        if (request.Quantity.Value <= 0)
        {
            throw new ArgumentException("Quantity must be positive.", nameof(request));
        }

        if (request.OrderType == OrderType.Limit && request.LimitPrice is null)
        {
            throw new ArgumentException("Limit orders require LimitPrice.", nameof(request));
        }

        if (request.OrderType == OrderType.Limit
            && request.LimitPrice is { } limitPrice
            && !request.IsSpreadOrder
            && limitPrice.Value <= 0m)
        {
            throw new ArgumentException("Single-leg limit orders require a positive LimitPrice.", nameof(request));
        }

        if (request.OrderType == OrderType.Market && request.LimitPrice is not null)
        {
            throw new ArgumentException("Market orders must not specify LimitPrice.", nameof(request));
        }

        if (request.SecondLeg is { } secondLeg)
        {
            if (secondLeg.Side is OrderSide.Unknown)
            {
                throw new ArgumentException("Spread second leg side is required.", nameof(request));
            }

            if (secondLeg.Side == request.Side)
            {
                throw new ArgumentException("Spread second leg side must oppose leg 1 side.", nameof(request));
            }
        }
    }
}

public sealed record OrderModification
{
    public Quantity? NewQuantity { get; init; }

    public Price? NewLimitPrice { get; init; }
}