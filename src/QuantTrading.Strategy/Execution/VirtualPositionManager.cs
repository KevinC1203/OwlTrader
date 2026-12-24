namespace QuantTrading.Strategy.Execution;

public enum StrategyExecutionMode
{
    Sync,
    AA,
}

public sealed record VirtualPositionState(int NetQuantity, decimal AvgEntryPrice);

public sealed class VirtualPositionManager
{
    private readonly Dictionary<string, VirtualPositionState> _positions = new(StringComparer.Ordinal);

    public StrategyExecutionMode Mode { get; set; } = StrategyExecutionMode.AA;

    public VirtualPositionState Get(string strategyEntryId) =>
        _positions.TryGetValue(strategyEntryId, out var state)
            ? state
            : new VirtualPositionState(0, 0m);

    public void Set(string strategyEntryId, VirtualPositionState state) =>
        _positions[strategyEntryId] = state;

    public int ComputeOrderDelta(string strategyEntryId, int desiredNetQuantity)
    {
        var current = Get(strategyEntryId).NetQuantity;
        return desiredNetQuantity - current;
    }

    public void ApplyFill(string strategyEntryId, int signedQuantityDelta, decimal fillPrice)
    {
        var current = Get(strategyEntryId);
        var newQty = current.NetQuantity + signedQuantityDelta;
        decimal avg = current.AvgEntryPrice;
        if (newQty == 0)
        {
            avg = 0m;
        }
        else if (Math.Sign(newQty) == Math.Sign(current.NetQuantity) && current.NetQuantity != 0)
        {
            var total = (Math.Abs(current.NetQuantity) * current.AvgEntryPrice) + (Math.Abs(signedQuantityDelta) * fillPrice);
            avg = total / Math.Abs(newQty);
        }
        else
        {
            avg = fillPrice;
        }

        _positions[strategyEntryId] = new VirtualPositionState(newQty, avg);
    }

    public bool AllowsIndependentPositions => Mode == StrategyExecutionMode.AA;
}