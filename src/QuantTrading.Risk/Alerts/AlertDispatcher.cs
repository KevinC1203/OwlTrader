namespace QuantTrading.Risk.Alerts;

using System.Threading.Channels;

public sealed class AlertDispatcher : IAsyncDisposable
{
    private readonly IReadOnlyList<IAlertNotifier> _notifiers;
    private readonly AlertSeverity _minimumSeverity;
    private readonly Channel<AlertMessage> _queue;
    private readonly Task _pump;
    private readonly CancellationTokenSource _cts = new();

    public AlertDispatcher(
        IEnumerable<IAlertNotifier> notifiers,
        AlertSeverity minimumSeverity = AlertSeverity.Warning,
        int queueCapacity = 256)
    {
        _notifiers = notifiers?.ToList() ?? [];
        _minimumSeverity = minimumSeverity;
        _queue = Channel.CreateBounded<AlertMessage>(new BoundedChannelOptions(queueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        _pump = Task.Run(PumpAsync);
    }

    public void Publish(AlertSeverity severity, string title, string body)
    {
        if (severity < _minimumSeverity)
        {
            return;
        }

        _queue.Writer.TryWrite(new AlertMessage(severity, title, body, DateTimeOffset.UtcNow));
    }

    public async Task PublishAndWaitForTestsAsync(AlertMessage message, CancellationToken cancellationToken)
    {
        await DispatchAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private async Task PumpAsync()
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    await DispatchAsync(message, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DispatchAsync(AlertMessage message, CancellationToken cancellationToken)
    {
        if (message.Severity < _minimumSeverity)
        {
            return;
        }

        var tasks = new List<Task>(_notifiers.Count);
        foreach (var notifier in _notifiers)
        {
            if (!notifier.IsConfigured)
            {
                continue;
            }

            tasks.Add(SafeNotifyAsync(notifier, message, cancellationToken));
        }

        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }

    private static async Task SafeNotifyAsync(
        IAlertNotifier notifier,
        AlertMessage message,
        CancellationToken cancellationToken)
    {
        try
        {
            await notifier.NotifyAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            await _pump.ConfigureAwait(false);
        }
        catch
        {
        }

        _cts.Dispose();
    }
}