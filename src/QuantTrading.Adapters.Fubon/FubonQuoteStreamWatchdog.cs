namespace QuantTrading.Adapters.Fubon;

public sealed class FubonQuoteStreamWatchdog
{
    private readonly TimeSpan _staleAfter;
    private readonly BoundedExponentialBackoff _backoff = new(maxAttempts: 5);
    private readonly object _gate = new();
    private DateTimeOffset _lastMessageUtc = DateTimeOffset.UtcNow;
    private Task? _recoveryTask;

    public FubonQuoteStreamWatchdog(TimeSpan? staleAfter = null)
    {
        _staleAfter = staleAfter ?? TimeSpan.FromSeconds(45);
    }

    public bool CircuitOpen
    {
        get
        {
            lock (_gate)
            {
                return _backoff.CircuitOpen;
            }
        }
    }

    public void OnMessageReceived() => _lastMessageUtc = DateTimeOffset.UtcNow;

    public void ResetBackoff()
    {
        lock (_gate)
        {
            _backoff.Reset();
        }
    }

    public bool IsStale() => DateTimeOffset.UtcNow - _lastMessageUtc > _staleAfter;

    public void ScheduleReconnect(
        string reason,
        Func<CancellationToken, Task<bool>> reconnect,
        Action<string>? onCircuitTripped,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_backoff.CircuitOpen || _recoveryTask is { IsCompleted: false })
            {
                return;
            }

            _recoveryTask = Task.Run(() => RunAsync(reason, reconnect, onCircuitTripped, cancellationToken), cancellationToken);
        }
    }

    private async Task RunAsync(
        string reason,
        Func<CancellationToken, Task<bool>> reconnect,
        Action<string>? onCircuitTripped,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan? delay;
            lock (_gate)
            {
                delay = _backoff.NextDelay();
                if (delay is null)
                {
                    onCircuitTripped?.Invoke(reason);
                    return;
                }
            }

            await Task.Delay(delay.Value, cancellationToken).ConfigureAwait(false);
            if (await reconnect(cancellationToken).ConfigureAwait(false))
            {
                OnMessageReceived();
                lock (_gate)
                {
                    _backoff.Reset();
                }

                return;
            }
        }
    }
}