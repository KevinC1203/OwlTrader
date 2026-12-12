namespace QuantTrading.Core.Tests;

using QuantTrading.Core.Clock;

public sealed class BacktestClockTests
{
    [Fact]
    public void BacktestClock_advance_to_fires_scheduled_callbacks_in_order()
    {
        var clock = new BacktestClock(0);
        var fired = new List<long>();
        clock.Schedule(100, () => fired.Add(100));
        clock.Schedule(50, () => fired.Add(50));
        clock.AdvanceTo(100);
        Assert.Equal([50, 100], fired);
        Assert.Equal(100, clock.UtcNowNs);
    }

    [Fact]
    public void BacktestClock_does_not_move_backwards()
    {
        var clock = new BacktestClock(100);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.AdvanceTo(50));
    }
}