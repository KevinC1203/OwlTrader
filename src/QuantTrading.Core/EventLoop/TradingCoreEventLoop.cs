namespace QuantTrading.Core.EventLoop;

using System.Threading.Channels;
using QuantTrading.Abstractions;

public sealed class TradingCoreEventLoop : ICoreEventLoop, IMessageBus, IAsyncDisposable
{
    private readonly CoreEventLoopOptions _options;
    private readonly CoreSequencer _sequencer = new();
    private readonly InProcessMessageBus _bus = new();
    private readonly Channel<IngressEnvelope> _ingress;
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _consumer;
    private int _started;
    private int _faulted;
    private long _ingressPosted;
    private readonly TaskCompletionSource _consumerStarted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TradingCoreEventLoop(CoreEventLoopOptions? options = null)
    {
        _options = options ?? new CoreEventLoopOptions();
        _ingress = Channel.CreateBounded<IngressEnvelope>(new BoundedChannelOptions(_options.IngressCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false,
        });

    }

    public event EventHandler<CoreHandlerFaultedEventArgs>? HandlerFaulted;

    public event EventHandler? Faulted;

    public bool IsCoreThread => CoreThreadContext.IsCoreThread;

    public long LastProcessedSequence => _sequencer.LastAssignedSequence;

    public bool IsFaulted => Volatile.Read(ref _faulted) == 1;

    public int IngressPendingCount
    {
        get
        {
            if (_ingress.Reader.CanCount)
            {
                return _ingress.Reader.Count;
            }

            var posted = Volatile.Read(ref _ingressPosted);
            var processed = LastProcessedSequence;
            return (int)Math.Max(0, posted - processed);
        }
    }

    public void Post<T>(T message)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(message);
        ThrowIfFaulted();

        if (Volatile.Read(ref _started) == 0)
        {
            throw new InvalidOperationException("Core event loop has not been started.");
        }

        if (_shutdown.IsCancellationRequested)
        {
            throw new InvalidOperationException("Core event loop is stopping and does not accept new messages.");
        }

        var envelope = new IngressEnvelope(message, DateTime.UtcNow);
        if (!_ingress.Writer.TryWrite(envelope))
        {
            MarkFaulted();
            throw new CoreIngressOverflowException(_options.IngressCapacity);
        }

        Interlocked.Increment(ref _ingressPosted);
    }

    public void Publish<T>(T message)
        where T : notnull => _bus.Publish(message);

    public void Send<T>(T command)
        where T : notnull => _bus.Send(command);

    public IDisposable Subscribe<T>(Action<T> handler)
        where T : notnull => _bus.Subscribe(handler);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            return _consumer ?? Task.CompletedTask;
        }

        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        _consumer = Task.Run(() => RunConsumerAsync(linked.Token), CancellationToken.None);
        return _consumerStarted.Task;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _started) == 0)
        {
            return;
        }

        _ingress.Writer.TryComplete();
        if (_consumer is not null)
        {
            await _consumer.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Volatile.Read(ref _started) != 0)
        {
            _shutdown.Cancel();
            _ingress.Writer.TryComplete();
            if (_consumer is not null)
            {
                try
                {
                    await _consumer.ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort shutdown.
                }
            }
        }

        _shutdown.Dispose();
    }

    private async Task RunConsumerAsync(CancellationToken cancellationToken)
    {
        _consumerStarted.TrySetResult();
        try
        {
            await foreach (var envelope in _ingress.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                ProcessMessage(envelope);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected on shutdown.
        }
        catch (Exception)
        {
            MarkFaulted();
            throw;
        }
    }

    private void ProcessMessage(IngressEnvelope envelope)
    {
        var sequence = _sequencer.Next();
        using var scope = CoreThreadContext.Enter(sequence);
        var ingressAge = DateTime.UtcNow - envelope.EnqueuedUtc;
        var level = CoreIngressSla.EvaluateLatency(ingressAge);
        if (level != CoreIngressHealthLevel.Ok)
        {
            _bus.Publish(new CoreIngressLatencyObserved(ingressAge, level));
        }

        try
        {
            _bus.PublishUntyped(envelope.Payload);
        }
        catch (Exception ex)
        {
            OnHandlerFault(ex, envelope.Payload);
            if (_options.FaultOnHandlerException)
            {
                MarkFaulted();
                throw;
            }
        }
    }

    private void OnHandlerFault(Exception exception, object message)
    {
        HandlerFaulted?.Invoke(this, new CoreHandlerFaultedEventArgs(exception, message));
        if (_options.FaultOnHandlerException)
        {
            MarkFaulted();
        }
    }

    private void MarkFaulted()
    {
        if (Interlocked.Exchange(ref _faulted, 1) == 0)
        {
            Faulted?.Invoke(this, EventArgs.Empty);
            _shutdown.Cancel();
            _ingress.Writer.TryComplete();
        }
    }

    private void ThrowIfFaulted()
    {
        if (IsFaulted)
        {
            throw new InvalidOperationException("Core event loop is in a faulted state.");
        }
    }

    private readonly record struct IngressEnvelope(object Payload, DateTime EnqueuedUtc);
}

public sealed class CoreHandlerFaultedEventArgs : EventArgs
{
    public CoreHandlerFaultedEventArgs(Exception exception, object message)
    {
        Exception = exception;
        Message = message;
    }

    public Exception Exception { get; }

    public object Message { get; }
}