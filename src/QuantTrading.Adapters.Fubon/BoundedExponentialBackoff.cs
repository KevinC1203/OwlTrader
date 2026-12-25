namespace QuantTrading.Adapters.Fubon;

public sealed class BoundedExponentialBackoff
{
    private readonly int _maxAttempts;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maxDelay;
    private int _attempts;

    public BoundedExponentialBackoff(int maxAttempts = 5, TimeSpan? initialDelay = null, TimeSpan? maxDelay = null)
    {
        if (maxAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        }

        _maxAttempts = maxAttempts;
        _initialDelay = initialDelay ?? TimeSpan.FromSeconds(1);
        _maxDelay = maxDelay ?? TimeSpan.FromSeconds(30);
    }

    public int Attempts => _attempts;

    public bool CircuitOpen => _attempts >= _maxAttempts;

    public TimeSpan? NextDelay()
    {
        if (_attempts >= _maxAttempts)
        {
            return null;
        }

        var factor = Math.Pow(2, _attempts);
        var delay = TimeSpan.FromMilliseconds(_initialDelay.TotalMilliseconds * factor);
        if (delay > _maxDelay)
        {
            delay = _maxDelay;
        }

        _attempts++;
        return delay;
    }

    public void Reset() => _attempts = 0;
}