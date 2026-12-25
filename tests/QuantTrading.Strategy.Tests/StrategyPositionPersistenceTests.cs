namespace QuantTrading.Strategy.Tests;

using QuantTrading.Strategy;

public sealed class StrategyPositionPersistenceTests
{
    [Fact]
    public void REQ_Wave2_AC01_RestorePositionSnapshot_PreservesManagedExitLevels()
    {
        var strategy = new PersistenceProbeStrategy();
        strategy.RestorePositionSnapshot(new StrategyPositionSnapshot(
            2,
            100m,
            EntryTimestampNs: 2,
            EntryBarIndex: 0,
            StopLossPoints: 10,
            ProfitTargetPoints: 20,
            TrailingStopPoints: 5,
            PeakFavorablePrice: 101,
            TroughFavorablePrice: 99,
            RestoredPositionPending: true));

        var exported = strategy.ExportPositionSnapshot();
        Assert.Equal(2, exported.NetQuantity);
        Assert.Equal(10, exported.StopLossPoints);
        Assert.Equal(20, exported.ProfitTargetPoints);
        Assert.True(exported.RestoredPositionPending);
    }

    private sealed class PersistenceProbeStrategy : StrategyBase
    {
        protected override void OnBarUpdate()
        {
        }
    }
}