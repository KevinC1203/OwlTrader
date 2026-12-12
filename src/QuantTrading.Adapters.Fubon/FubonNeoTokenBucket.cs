namespace QuantTrading.Adapters.Fubon;

/// <summary>Sliding 1s window rate limit (REQ-011 / fubon-execution.md §7).</summary>
public sealed class FubonNeoTokenBucket
{
    private readonly int _maxPerSecond;
    private readonly Queue<DateTime> _timestamps = new();
    private readonly object _gate = new();

    public FubonNeoTokenBucket(int maxPerSecond) =>
        _maxPerSecond = maxPerSecond > 0 ? maxPerSecond : throw new ArgumentOutOfRangeException(nameof(maxPerSecond));

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                Prune();
                if (_timestamps.Count < _maxPerSecond)
                {
                    _timestamps.Enqueue(DateTime.UtcNow);
                    return;
                }
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Prune()
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromSeconds(1);
        while (_timestamps.Count > 0 && _timestamps.Peek() < cutoff)
        {
            _timestamps.Dequeue();
        }
    }
}