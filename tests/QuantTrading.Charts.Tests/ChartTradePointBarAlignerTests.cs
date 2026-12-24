using QuantTrading.Charts;

namespace QuantTrading.Charts.Tests;

public sealed class ChartTradePointBarAlignerTests
{
    private const long BarOpen = 1_735_689_600L;

    [Theory]
    [InlineData(10)]
    [InlineData(37)]
    public void REQ005_BarAligner_MidBarFillSnapsToOpen(int offsetSeconds)
    {
        var raw = BarOpen + offsetSeconds;
        var snapped = ChartTradePointBarAligner.SnapToBarOpen(raw, intervalSeconds: 60);
        Assert.Equal(BarOpen, snapped);
    }

    [Fact]
    public void REQ005_BarAligner_SortsAscendingAfterSnap()
    {
        var points = new[]
        {
            new ChartTradePointDto(ChartTradePointKind.ShortExit, BarOpen + 37, 100m, 1m, "平空", "backtest"),
            new ChartTradePointDto(ChartTradePointKind.LongEntry, BarOpen + 10, 99m, 1m, "多", "backtest"),
        };

        var aligned = ChartTradePointBarAligner.AlignAndSort(points, "1m");

        Assert.Equal(2, aligned.Count);
        Assert.Equal(BarOpen, aligned[0].TimeUtcSeconds);
        Assert.Equal(BarOpen, aligned[1].TimeUtcSeconds);
        Assert.True(aligned[0].TimeUtcSeconds <= aligned[1].TimeUtcSeconds);
    }
}