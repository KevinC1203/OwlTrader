namespace QuantTrading.Domain;

/// <summary>REQ-002 INV-1/INV-2 quantity identity checks.</summary>
public static class OrderQuantityInvariant
{
    public static void Validate(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (order.FilledQuantity.Value < 0
            || order.LeavesQuantity.Value < 0
            || order.ClosedQuantity.Value < 0)
        {
            throw new InvalidOperationException("Order quantities cannot be negative.");
        }

        var sum = order.FilledQuantity.Value + order.LeavesQuantity.Value + order.ClosedQuantity.Value;
        if (sum != order.OriginalQuantity.Value)
        {
            throw new InvalidOperationException(
                $"Order quantity identity violated: {order.FilledQuantity.Value} + {order.LeavesQuantity.Value} + {order.ClosedQuantity.Value} != {order.OriginalQuantity.Value}.");
        }
    }
}