namespace QuantTrading.Execution;

using QuantTrading.Domain;

/// <summary>Derives reconciliation targets and fill deltas from broker snapshots (REQ-002 §5).</summary>
public static class OrderReconciliationPlanner
{
    public sealed record Plan(
        OrderReconciliationTarget? Target,
        decimal FillQuantityDelta,
        bool StillUnknown,
        string? Reason);

    public static Plan PlanFromSnapshot(Order order, BrokerOrderSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (order.Status != OrderStatus.Unknown)
        {
            return new(null, 0, false, "Reconciliation applies only to Unknown orders.");
        }

        var statusPlan = FubonReconciliationStatusInterpreter.Interpret(snapshot.BrokerStatus, snapshot.ErrorMessage);
        if (statusPlan.IsMissing)
        {
            return new(null, 0, true, "Order not found in broker query.");
        }

        var filledLot = snapshot.BrokerFilledLot;
        var coreFilled = order.FilledQuantity.Value;
        var fillDelta = Math.Max(0, filledLot - coreFilled);

        if (statusPlan.Target is OrderReconciliationTarget.Rejected)
        {
            return new(OrderReconciliationTarget.Rejected, 0, false, null);
        }

        if (statusPlan.Target is OrderReconciliationTarget.Canceled)
        {
            return new(OrderReconciliationTarget.Canceled, fillDelta, false, null);
        }

        if (filledLot >= order.OriginalQuantity.Value)
        {
            return new(OrderReconciliationTarget.Filled, fillDelta, false, null);
        }

        if (filledLot > 0)
        {
            return new(OrderReconciliationTarget.WorkingPartiallyFilled, fillDelta, false, null);
        }

        if (statusPlan.Target is OrderReconciliationTarget.WorkingAccepted)
        {
            return new(OrderReconciliationTarget.WorkingAccepted, 0, false, null);
        }

        return new(null, 0, true, "Broker row did not resolve Unknown order.");
    }
}

/// <summary>Minimal status interpretation for reconciliation queries (mirrors integration §3).</summary>
internal static class FubonReconciliationStatusInterpreter
{
    internal sealed record Interpretation(bool IsMissing, OrderReconciliationTarget? Target);

    public static Interpretation Interpret(int brokerStatus, string? errorMessage)
    {
        return brokerStatus switch
        {
            10 => new(false, OrderReconciliationTarget.WorkingAccepted),
            30 or 40 => new(false, OrderReconciliationTarget.Canceled),
            50 => new(false, OrderReconciliationTarget.Filled),
            90 => new(false, OrderReconciliationTarget.Rejected),
            9 => new(false, null),
            -1 => new(true, null),
            _ => new(false, null),
        };
    }
}