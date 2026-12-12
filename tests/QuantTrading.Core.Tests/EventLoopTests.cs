namespace QuantTrading.Core.Tests;

using QuantTrading.Core.EventLoop;

public sealed class EventLoopTests
{
    [Fact]
    public async Task Core_FIFO_ordering_for_posted_messages()
    {
        await using var loop = new TradingCoreEventLoop();
        var order = new List<int>();
        using var gate = new ManualResetEventSlim(false);
        loop.Subscribe<int>(value =>
        {
            if (value == 1)
            {
                gate.Wait(TimeSpan.FromSeconds(2));
            }

            order.Add(value);
        });

        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        loop.Post(2);
        loop.Post(3);
        gate.Set();
        await WaitUntilAsync(() => order.Count == 3, TimeSpan.FromSeconds(3));
        Assert.Equal([1, 2, 3], order);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_sequence_numbers_are_monotonic()
    {
        await using var loop = new TradingCoreEventLoop();
        var sequences = new List<long>();
        loop.Subscribe<int>(_ => sequences.Add(Core.CoreExecutionContext.CurrentSequence));

        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        loop.Post(2);
        loop.Post(3);
        await WaitUntilAsync(() => sequences.Count == 3, TimeSpan.FromSeconds(3));
        Assert.Equal([1L, 2L, 3L], sequences);
        Assert.Equal(3L, loop.LastProcessedSequence);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_subscription_dispose_stops_delivery()
    {
        await using var loop = new TradingCoreEventLoop();
        var count = 0;
        var subscription = loop.Subscribe<int>(_ => count++);
        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        await WaitUntilAsync(() => count == 1, TimeSpan.FromSeconds(2));
        subscription.Dispose();
        loop.Post(2);
        await Task.Delay(100);
        Assert.Equal(1, count);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_publish_off_core_thread_throws()
    {
        await using var loop = new TradingCoreEventLoop();
        await loop.StartAsync(CancellationToken.None);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await Task.Run(() => loop.Publish("illegal")).ConfigureAwait(false);
        });
        Assert.Contains("core thread", ex.Message, StringComparison.OrdinalIgnoreCase);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_handler_exception_invokes_fault_event_without_faulting_by_default()
    {
        await using var loop = new TradingCoreEventLoop();
        CoreHandlerFaultedEventArgs? args = null;
        loop.HandlerFaulted += (_, eventArgs) => args = eventArgs;
        loop.Subscribe<int>(_ => throw new InvalidOperationException("boom"));

        await loop.StartAsync(CancellationToken.None);
        loop.Post(42);
        await WaitUntilAsync(() => args is not null, TimeSpan.FromSeconds(2));
        Assert.False(loop.IsFaulted);
        Assert.Equal(42, args!.Message);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_reentrant_publish_throws()
    {
        await using var loop = new TradingCoreEventLoop();
        Exception? caught = null;
        loop.Subscribe<int>(_ =>
        {
            try
            {
                loop.Publish("nested");
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });

        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        await WaitUntilAsync(() => caught is not null, TimeSpan.FromSeconds(2));
        Assert.IsType<CoreReentrancyException>(caught);
        await loop.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Core_ingress_overflow_faults_loop()
    {
        var options = new CoreEventLoopOptions { IngressCapacity = 1 };
        await using var loop = new TradingCoreEventLoop(options);
        var entered = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        loop.Subscribe<int>(_ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(2));
        });

        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));
        loop.Post(2);
        await Task.Delay(50);
        var ex = Assert.Throws<CoreIngressOverflowException>(() => loop.Post(3));
        Assert.Equal(1, ex.Capacity);
        await WaitUntilAsync(() => loop.IsFaulted, TimeSpan.FromSeconds(2));
        release.Set();
        await loop.StopAsync(CancellationToken.None);
    }

  [Fact]
    public async Task Core_stop_drains_queued_messages()
    {
        await using var loop = new TradingCoreEventLoop();
        var count = 0;
        loop.Subscribe<int>(_ => count++);
        await loop.StartAsync(CancellationToken.None);
        loop.Post(1);
        loop.Post(2);
        await loop.StopAsync(CancellationToken.None);
        Assert.Equal(2, count);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException("Condition was not met before timeout.");
    }
}