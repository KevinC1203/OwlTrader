namespace QuantTrading.Adapters.Fubon;

using QuantTrading.Domain;

public sealed class FubonSdkTransientErrorRecovery
{
    private readonly Func<CancellationToken, Task<bool>> _recover;
    private readonly Action<string> _onCircuitTripped;
    private readonly BoundedExponentialBackoff _backoff;
    private readonly object _gate = new();
    private Task? _recoveryTask;

    public FubonSdkTransientErrorRecovery(
        Func<CancellationToken, Task<bool>> recover,
        Action<string>? onCircuitTripped = null,
        BoundedExponentialBackoff? backoff = null)
    {
        _recover = recover;
        _onCircuitTripped = onCircuitTripped ?? (_ => { });
        _backoff = backoff ?? new BoundedExponentialBackoff(maxAttempts: 5);
    }

    public bool IsCircuitOpen
    {
        get
        {
            lock (_gate)
            {
                return _backoff.CircuitOpen;
            }
        }
    }

    public void ScheduleRecovery(string code, string message, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_backoff.CircuitOpen)
            {
                return;
            }

            if (_recoveryTask is { IsCompleted: false })
            {
                return;
            }

            _recoveryTask = Task.Run(() => RunRecoveryAsync($"{code}:{message}", cancellationToken), cancellationToken);
        }
    }

    private async Task RunRecoveryAsync(string reason, CancellationToken cancellationToken)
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
                    _onCircuitTripped(reason);
                    return;
                }
            }

            await Task.Delay(delay.Value, cancellationToken).ConfigureAwait(false);
            var ok = await _recover(cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                lock (_gate)
                {
                    _backoff.Reset();
                }

                return;
            }
        }
    }
}