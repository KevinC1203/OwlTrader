namespace QuantTrading.Core.Clock;

using QuantTrading.Abstractions;

public sealed class LiveClock : IClock
{
    private readonly object _timerGate = new();
    private readonly Dictionary<Guid, TimerRegistration> _timers = new();
    private int _disposed;

    public long UtcNowNs => ToUnixNs(UtcNow);

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public Guid Schedule(long timestampNs, Action callback)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        ArgumentNullException.ThrowIfNull(callback);

        var due = FromUnixNs(timestampNs);
        var delay = due - DateTimeOffset.UtcNow;
        if (delay < TimeSpan.Zero)
        {
            delay = TimeSpan.Zero;
        }

        var id = Guid.NewGuid();
        var timer = new Timer(
            _ =>
            {
                try
                {
                    callback();
                }
                catch
                {
                    // Timer callbacks are user code; do not fault the clock.
                }
            },
            null,
            delay,
            Timeout.InfiniteTimeSpan);

        lock (_timerGate)
        {
            _timers[id] = new TimerRegistration(timer);
        }

        return id;
    }

    public bool Cancel(Guid timerId)
    {
        lock (_timerGate)
        {
            if (!_timers.TryGetValue(timerId, out var registration))
            {
                return false;
            }

            registration.Timer.Dispose();
            _timers.Remove(timerId);
            return true;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        lock (_timerGate)
        {
            foreach (var registration in _timers.Values)
            {
                registration.Timer.Dispose();
            }

            _timers.Clear();
        }
    }

    private static long ToUnixNs(DateTimeOffset value) =>
        value.ToUnixTimeMilliseconds() * 1_000_000L
        + (value.Ticks % TimeSpan.TicksPerMillisecond) * 100L;

    private static DateTimeOffset FromUnixNs(long unixNs)
    {
        var milliseconds = unixNs / 1_000_000L;
        var remainderNs = unixNs % 1_000_000L;
        var ticksRemainder = remainderNs / 100L;
        return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).AddTicks(ticksRemainder);
    }

    private readonly record struct TimerRegistration(Timer Timer);
}