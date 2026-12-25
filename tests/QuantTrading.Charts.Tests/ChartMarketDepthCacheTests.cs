namespace QuantTrading.Charts.Tests;

using QuantTrading.Adapters.Fubon;

public sealed class ChartMarketDepthCacheTests
{
    [Fact]
    public void REQ_ChartDepth_Cache_ReturnsLatestSnapshotPerSymbol()
    {
        var cache = new ChartMarketDepthCache();
        cache.Update(new FubonNeoDepthSnapshot(
            "TX",
            100m,
            [new FubonNeoDepthLevel(99m, 2m)],
            [new FubonNeoDepthLevel(101m, 1m)],
            1_700_000_000L));

        var row = cache.TryGet("TX");
        Assert.NotNull(row);
        Assert.Equal(100m, row.Ltp);
        Assert.Single(row.Bids);
        Assert.Equal(99m, row.Bids[0].Price);
    }
}