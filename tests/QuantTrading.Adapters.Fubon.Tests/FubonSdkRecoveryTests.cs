namespace QuantTrading.Adapters.Fubon.Tests;

using QuantTrading.Adapters.Fubon;

public sealed class FubonSdkRecoveryTests
{
    [Fact]
    public async Task REQ_Wave2_AC07_SdkRecovery_SucceedsResetsBackoff()
    {
        var attempts = 0;
        var tripped = false;
        var recovery = new FubonSdkTransientErrorRecovery(
            _ =>
            {
                attempts++;
                return Task.FromResult(attempts >= 2);
            },
            _ => tripped = true);
        recovery.ScheduleRecovery("300", "session");
        await Task.Delay(4000);
        Assert.False(tripped);
        Assert.False(recovery.IsCircuitOpen);
        Assert.True(attempts >= 2);
    }

    [Fact]
    public async Task REQ002_AC14_SdkEvent301_TriggersReconnectRecovery()
    {
        var attempts = 0;
        var backoff = new BoundedExponentialBackoff(3, TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(100));
        var recovery = new FubonSdkTransientErrorRecovery(
            _ =>
            {
                attempts++;
                return Task.FromResult(true);
            },
            _ => { },
            backoff);
        recovery.ScheduleRecovery("301", "pong missed");
        await Task.Delay(200);
        Assert.Equal(1, attempts);
        Assert.False(recovery.IsCircuitOpen);
    }

    [Fact]
    public async Task REQ_Wave2_AC08_SdkRecovery_CircuitOpensAfterMaxAttempts()
    {
        string? reason = null;
        var backoff = new BoundedExponentialBackoff(3, TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(100));
        var recovery = new FubonSdkTransientErrorRecovery(_ => Task.FromResult(false), r => reason = r, backoff);
        recovery.ScheduleRecovery("304", "drop");
        await Task.Delay(500);
        Assert.True(recovery.IsCircuitOpen);
        Assert.NotNull(reason);
    }

    [Fact]
    public async Task REQ_Wave2_AC09_QuoteWatchdog_StaleTriggersReconnect()
    {
        var watchdog = new FubonQuoteStreamWatchdog(TimeSpan.FromMilliseconds(50));
        var calls = 0;
        watchdog.OnMessageReceived();
        await Task.Delay(80);
        watchdog.ScheduleReconnect(
            "stale",
            _ =>
            {
                calls++;
                return Task.FromResult(true);
            },
            null);
        await Task.Delay(2000);
        Assert.Equal(1, calls);
    }
}