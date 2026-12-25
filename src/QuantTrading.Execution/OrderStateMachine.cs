namespace QuantTrading.Execution;

using QuantTrading.Domain;

public static class OrderStateMachine
{
    public static OrderTransitionResult Apply(
        Order order,
        OrderStimulus stimulus,
        UtcNanoseconds eventTime,
        decimal fillQuantityDelta = 0,
        OrderReconciliationTarget? reconciliationTarget = null)
    {
        ArgumentNullException.ThrowIfNull(order);

        return stimulus switch
        {
            OrderStimulus.LocalValidationFailed => FromInitializedToDenied(order, eventTime),
            OrderStimulus.SubmittedToBroker => FromInitializedToPendingSubmit(order, eventTime),
            OrderStimulus.BrokerAccepted => ApplyBrokerAccepted(order, eventTime),
            OrderStimulus.BrokerRejected => ApplyBrokerRejected(order, eventTime),
            OrderStimulus.FillQuantityApplied => ApplyFill(order, eventTime, fillQuantityDelta),
            OrderStimulus.CancelRequested => ApplyCancelRequested(order, eventTime),
            OrderStimulus.CancelSucceeded => ApplyCancelSucceeded(order, eventTime),
            OrderStimulus.CancelFailed => ApplyCancelFailed(order, eventTime),
            OrderStimulus.DisconnectedOrTimeout => ApplyUnknown(order, eventTime),
            OrderStimulus.SessionExpired => ApplyExpired(order, eventTime),
            OrderStimulus.RemainderCanceled => ApplyRemainderCanceled(order, eventTime),
            OrderStimulus.ReconciledFromUnknown => new(order, false, false, null, null),
            OrderStimulus.ReconciliationOutcomeApplied => ApplyReconciliationOutcome(
                order,
                eventTime,
                reconciliationTarget),
            OrderStimulus.ModifyRequested => ApplyModifyRequested(order, eventTime),
            OrderStimulus.ModifySucceeded => ApplyModifySucceeded(order, eventTime),
            OrderStimulus.ModifyFailed => ApplyModifyFailed(order, eventTime),
            _ => Invalid(order, $"Unsupported stimulus {stimulus}."),
        };
    }

    private static OrderTransitionResult FromInitializedToDenied(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.Initialized)
        {
            return Invalid(order, "Local validation failed is only valid from Initialized.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Denied,
                FilledQuantity = Quantity.Zero,
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = order.OriginalQuantity,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Rejected);
    }

    private static OrderTransitionResult FromInitializedToPendingSubmit(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.Initialized)
        {
            return Invalid(order, "Submit is only valid from Initialized.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.PendingSubmit,
                FilledQuantity = Quantity.Zero,
                LeavesQuantity = order.OriginalQuantity,
                ClosedQuantity = Quantity.Zero,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Submitted);
    }

    private static OrderTransitionResult ApplyBrokerAccepted(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is not (OrderStatus.PendingSubmit or OrderStatus.Unknown))
        {
            if (order.Status == OrderStatus.PendingCancel)
            {
                return NoChange(order);
            }

            return Invalid(order, "Broker accepted is not valid from the current state.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Accepted,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Accepted);
    }

    private static OrderTransitionResult ApplyBrokerRejected(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.PendingSubmit)
        {
            return Invalid(order, "Broker rejected is only valid from PendingSubmit.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Rejected,
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = order.OriginalQuantity,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Rejected);
    }

    private static OrderTransitionResult ApplyFill(Order order, UtcNanoseconds eventTime, decimal fillQuantityDelta)
    {
        if (fillQuantityDelta <= 0)
        {
            return Invalid(order, "Fill quantity must be positive.");
        }

        if (order.Status is OrderStatus.Denied or OrderStatus.Rejected or OrderStatus.Filled
            or OrderStatus.Expired)
        {
            return Invalid(order, "Fill is not allowed on a terminal order state.");
        }

        if (order.Status == OrderStatus.Initialized)
        {
            return Invalid(order, "Fill is not allowed before submit.");
        }

        if (order.Status == OrderStatus.PendingCancel)
        {
            return NoChange(order);
        }

        var newFilled = order.FilledQuantity.Value + fillQuantityDelta;
        if (newFilled > order.OriginalQuantity.Value)
        {
            return Invalid(order, "Fill would exceed original quantity.");
        }

        var newLeaves = order.OriginalQuantity.Value - newFilled - order.ClosedQuantity.Value;
        if (newLeaves < 0)
        {
            return Invalid(order, "Fill would exceed leaves quantity.");
        }

        var status = newFilled == order.OriginalQuantity.Value
            ? OrderStatus.Filled
            : OrderStatus.PartiallyFilled;

        var eventKind = status == OrderStatus.Filled
            ? OrderEventKind.Filled
            : OrderEventKind.PartiallyFilled;

        return Transition(
            order,
            order with
            {
                Status = status,
                FilledQuantity = new Quantity(newFilled),
                LeavesQuantity = new Quantity(newLeaves),
                UpdatedTimestamp = eventTime,
            },
            eventKind);
    }

    private static OrderTransitionResult ApplyCancelRequested(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is not (OrderStatus.Accepted or OrderStatus.PartiallyFilled))
        {
            return Invalid(order, "Cancel request is only valid from Accepted or PartiallyFilled.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.PendingCancel,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.CancelRequested);
    }

    private static OrderTransitionResult ApplyCancelSucceeded(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.PendingCancel)
        {
            return Invalid(order, "Cancel success is only valid from PendingCancel.");
        }

        var closed = order.ClosedQuantity.Value + order.LeavesQuantity.Value;
        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Canceled,
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = new Quantity(closed),
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Canceled);
    }

    private static OrderTransitionResult ApplyCancelFailed(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.PendingCancel)
        {
            return Invalid(order, "Cancel failed is only valid from PendingCancel.");
        }

        var status = order.FilledQuantity.Value switch
        {
            0 => OrderStatus.Accepted,
            var filled when filled < order.OriginalQuantity.Value => OrderStatus.PartiallyFilled,
            _ => OrderStatus.Filled,
        };

        return Transition(
            order,
            order with
            {
                Status = status,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.CancelRejected);
    }

    private static OrderTransitionResult ApplyUnknown(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is OrderStatus.Denied or OrderStatus.Rejected or OrderStatus.Filled
            or OrderStatus.Canceled or OrderStatus.Expired)
        {
            return Invalid(order, "Cannot move terminal orders to Unknown.");
        }

        if (order.Status == OrderStatus.Unknown)
        {
            return NoChange(order);
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Unknown,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Unknown);
    }

    private static OrderTransitionResult ApplyExpired(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is OrderStatus.Denied or OrderStatus.Rejected or OrderStatus.Filled
            or OrderStatus.Canceled or OrderStatus.Expired)
        {
            return Invalid(order, "Cannot expire a terminal order.");
        }

        var closed = order.ClosedQuantity.Value + order.LeavesQuantity.Value;
        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Expired,
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = new Quantity(closed),
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Canceled);
    }

    private static OrderTransitionResult ApplyReconciliationOutcome(
        Order order,
        UtcNanoseconds eventTime,
        OrderReconciliationTarget? target)
    {
        if (order.Status != OrderStatus.Unknown)
        {
            return Invalid(order, "Reconciliation outcomes apply only from Unknown.");
        }

        if (target is null)
        {
            return Invalid(order, "Reconciliation target is required.");
        }

        return target.Value switch
        {
            OrderReconciliationTarget.WorkingAccepted => Transition(
                order,
                order with
                {
                    Status = OrderStatus.Accepted,
                    UpdatedTimestamp = eventTime,
                },
                OrderEventKind.Reconciled),
            OrderReconciliationTarget.WorkingPartiallyFilled => Transition(
                order,
                order with
                {
                    Status = OrderStatus.PartiallyFilled,
                    UpdatedTimestamp = eventTime,
                },
                OrderEventKind.Reconciled),
            OrderReconciliationTarget.Filled => Transition(
                order,
                order with
                {
                    Status = OrderStatus.Filled,
                    FilledQuantity = order.OriginalQuantity,
                    LeavesQuantity = Quantity.Zero,
                    UpdatedTimestamp = eventTime,
                },
                OrderEventKind.Reconciled),
            OrderReconciliationTarget.Canceled => Transition(
                order,
                order with
                {
                    Status = OrderStatus.Canceled,
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = order.OriginalQuantity,
                    UpdatedTimestamp = eventTime,
                },
                OrderEventKind.Reconciled),
            OrderReconciliationTarget.Rejected => Transition(
                order,
                order with
                {
                    Status = OrderStatus.Rejected,
                    LeavesQuantity = Quantity.Zero,
                    ClosedQuantity = order.OriginalQuantity,
                    UpdatedTimestamp = eventTime,
                },
                OrderEventKind.Reconciled),
            _ => Invalid(order, $"Unsupported reconciliation target {target}."),
        };
    }

    private static OrderTransitionResult ApplyModifyRequested(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is not (OrderStatus.Accepted or OrderStatus.PartiallyFilled))
        {
            return Invalid(order, "Modify request is only valid from Accepted or PartiallyFilled.");
        }

        return Transition(
            order,
            order with
            {
                Status = OrderStatus.PendingUpdate,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.UpdateRequested);
    }

    private static OrderTransitionResult ApplyModifySucceeded(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.PendingUpdate)
        {
            return Invalid(order, "Modify success is only valid from PendingUpdate.");
        }

        var status = order.FilledQuantity.Value switch
        {
            0 => OrderStatus.Accepted,
            var filled when filled < order.OriginalQuantity.Value => OrderStatus.PartiallyFilled,
            _ => OrderStatus.Filled,
        };

        return Transition(
            order,
            order with
            {
                Status = status,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Updated);
    }

    private static OrderTransitionResult ApplyModifyFailed(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status != OrderStatus.PendingUpdate)
        {
            return Invalid(order, "Modify failed is only valid from PendingUpdate.");
        }

        var status = order.FilledQuantity.Value switch
        {
            0 => OrderStatus.Accepted,
            var filled when filled < order.OriginalQuantity.Value => OrderStatus.PartiallyFilled,
            _ => OrderStatus.Filled,
        };

        return Transition(
            order,
            order with
            {
                Status = status,
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.UpdateRejected);
    }

    private static OrderTransitionResult ApplyRemainderCanceled(Order order, UtcNanoseconds eventTime)
    {
        if (order.Status is OrderStatus.Denied or OrderStatus.Rejected or OrderStatus.Filled
            or OrderStatus.Canceled or OrderStatus.Expired)
        {
            return Invalid(order, "Remainder cancel is not valid on terminal orders.");
        }

        var closed = order.ClosedQuantity.Value + order.LeavesQuantity.Value;
        return Transition(
            order,
            order with
            {
                Status = OrderStatus.Canceled,
                LeavesQuantity = Quantity.Zero,
                ClosedQuantity = new Quantity(closed),
                UpdatedTimestamp = eventTime,
            },
            OrderEventKind.Canceled);
    }

    private static OrderTransitionResult Transition(Order before, Order after, OrderEventKind eventKind)
    {
        OrderQuantityInvariant.Validate(after);
        return new(after, before.Status != after.Status, false, null, eventKind);
    }

    private static OrderTransitionResult NoChange(Order order) =>
        new(order, false, false, null, null);

    private static OrderTransitionResult Invalid(Order order, string message) =>
        new(order, false, true, message, null);
}