namespace QuantTrading.Adapters.Fubon;

public sealed class FubonMinuteRateLimiter
{
    private readonly int _maxPerMinute;
    private readonly Queue<DateTime> _timestamps = new();
    private readonly object _gate = new();

    public FubonMinuteRateLimiter(int maxPerMinute) =>
        _maxPerMinute = maxPerMinute > 0 ? maxPerMinute : throw new ArgumentOutOfRangeException(nameof(maxPerMinute));

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                Prune();
                if (_timestamps.Count < _maxPerMinute)
                {
                    _timestamps.Enqueue(DateTime.UtcNow);
                    return;
                }
            }

            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Prune()
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(1);
        while (_timestamps.Count > 0 && _timestamps.Peek() < cutoff)
        {
            _timestamps.Dequeue();
        }
    }
}
