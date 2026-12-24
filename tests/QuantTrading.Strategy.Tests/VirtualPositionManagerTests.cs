namespace QuantTrading.Strategy.Tests;

using QuantTrading.Strategy.Execution;

public sealed class VirtualPositionManagerTests
{
    [Fact]
    public void REQ_VirtualPositionManager_AA_TwoStrategiesDoNotNetEachOther()
    {
        var mgr = new VirtualPositionManager { Mode = StrategyExecutionMode.AA };
        mgr.ApplyFill("strategy-a", 2, 18000m);
        mgr.ApplyFill("strategy-b", -1, 18010m);
        Assert.Equal(2, mgr.Get("strategy-a").NetQuantity);
        Assert.Equal(-1, mgr.Get("strategy-b").NetQuantity);
        Assert.Equal(0, mgr.ComputeOrderDelta("strategy-a", 2));
        Assert.Equal(-2, mgr.ComputeOrderDelta("strategy-b", -3));
    }
}