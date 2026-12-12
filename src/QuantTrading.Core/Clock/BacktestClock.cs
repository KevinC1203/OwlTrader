namespace QuantTrading.Core.Clock;

using QuantTrading.Abstractions;

/// <summary>Deterministic event-time clock for backtest and replay.</summary>
public sealed class BacktestClock : IClock
{
    private readonly SortedDictionary<long, List<Action>> _scheduled = new();
    private long _nowNs;

    public BacktestClock(long initialUtcNs = 0) => _nowNs = initialUtcNs;

    public long UtcNowNs => _nowNs;

    public DateTimeOffset UtcNow => DateTimeOffset.FromUnixTimeMilliseconds(_nowNs / 1_000_000L);

    public Guid Schedule(long timestampNs, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var id = Guid.NewGuid();
        ScheduleAt(timestampNs, callback);
        return id;
    }

    public bool Cancel(Guid timerId) => false;

    public void AdvanceTo(long utcNs)
    {
        if (utcNs < _nowNs)
        {
            throw new ArgumentOutOfRangeException(nameof(utcNs), utcNs, "Backtest time cannot move backwards.");
        }

        while (_scheduled.Count > 0)
        {
            using var enumerator = _scheduled.GetEnumerator();
            if (!enumerator.MoveNext())
            {
                break;
            }

            var nextTime = enumerator.Current.Key;
            if (nextTime > utcNs)
            {
                break;
            }

            var callbacks = _scheduled[nextTime];
            _scheduled.Remove(nextTime);
            _nowNs = nextTime;
            foreach (var callback in callbacks)
            {
                callback();
            }
        }

        _nowNs = utcNs;
    }

    private void ScheduleAt(long timestampNs, Action callback)
    {
        if (!_scheduled.TryGetValue(timestampNs, out var list))
        {
            list = [];
            _scheduled[timestampNs] = list;
        }

        list.Add(callback);
    }
}