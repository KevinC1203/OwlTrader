namespace QuantTrading.Execution;

using QuantTrading.Domain;

public static class OrderModificationValidator
{
    public static bool TryValidate(
        Order order,
        OrderModification modification,
        out string code,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(modification);

        modification = Normalize(order, modification);

        if (modification.NewLimitPrice is null && modification.NewQuantity is null)
        {
            code = "MODIFY_EMPTY";
            reason = "At least one of price or quantity must be supplied.";
            return false;
        }

        if (modification.NewLimitPrice is { } limit && limit.Value <= 0)
        {
            code = "MODIFY_PRICE";
            reason = "Limit price must be greater than zero.";
            return false;
        }

        if (order.Status is not (OrderStatus.Accepted or OrderStatus.PartiallyFilled))
        {
            code = "MODIFY_BAD_STATE";
            reason = $"Order cannot be modified from status {order.Status}.";
            return false;
        }

        if (order.OrderType != OrderType.Limit && modification.NewLimitPrice is not null)
        {
            code = "MODIFY_PRICE_MARKET";
            reason = "Only limit orders support price amendment.";
            return false;
        }

        if (modification.NewQuantity is { } newQty)
        {
            if (newQty.Value <= 0)
            {
                code = "MODIFY_QTY";
                reason = "Quantity must be positive.";
                return false;
            }

            if (newQty.Value < order.FilledQuantity.Value)
            {
                code = "MODIFY_QTY_BELOW_FILL";
                reason = "New quantity cannot be below filled quantity.";
                return false;
            }

            if (newQty.Value > order.OriginalQuantity.Value)
            {
                code = "MODIFY_QTY_INCREASE";
                reason = "Only quantity reduction is supported.";
                return false;
            }
        }

        code = string.Empty;
        reason = string.Empty;
        return true;
    }

    /// <summary>Removes quantity/price fields that are unchanged from the working order.</summary>
    public static OrderModification Normalize(Order order, OrderModification modification)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(modification);

        var newQty = modification.NewQuantity;
        if (newQty is { } qtyField && qtyField.Value == order.OriginalQuantity.Value)
        {
            newQty = null;
        }

        Price? newPrice = modification.NewLimitPrice;
        if (newPrice is { } priceField && order.LimitPrice is { } current
            && priceField.Value == current.Value)
        {
            newPrice = null;
        }

        return modification with
        {
            NewQuantity = newQty,
            NewLimitPrice = newPrice,
        };
    }

    public static OrderRequest ToRiskProbeRequest(Order order, OrderModification modification)
    {
        modification = Normalize(order, modification);
        var qty = modification.NewQuantity ?? order.OriginalQuantity;
        var leaves = qty.Value - order.FilledQuantity.Value;
        return new OrderRequest
        {
            InstrumentId = order.InstrumentId,
            Side = order.Side,
            OrderType = order.OrderType,
            Quantity = new Quantity(leaves),
            LimitPrice = modification.NewLimitPrice ?? order.LimitPrice,
            TimeInForce = order.TimeInForce,
            StrategyId = order.StrategyId,
            AccountId = order.AccountId,
            ClientOrderId = order.ClientOrderId,
        };
    }

    public static Order ApplyModification(Order order, OrderModification modification, UtcNanoseconds eventTime)
    {
        modification = Normalize(order, modification);
        var newOriginal = modification.NewQuantity ?? order.OriginalQuantity;
        var newPrice = modification.NewLimitPrice ?? order.LimitPrice;
        var newLeaves = new Quantity(newOriginal.Value - order.FilledQuantity.Value - order.ClosedQuantity.Value);
        OrderQuantityInvariant.Validate(order with
        {
            OriginalQuantity = newOriginal,
            LimitPrice = newPrice,
            LeavesQuantity = newLeaves,
        });
        return order with
        {
            OriginalQuantity = newOriginal,
            LimitPrice = newPrice,
            LeavesQuantity = newLeaves,
            UpdatedTimestamp = eventTime,
        };
    }
}