namespace QuantTrading.Core.Execution;

using System.Threading.Channels;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class ExecutionIoWorker : IAsyncDisposable
{
    private readonly Channel<OutboundExecutionIntent> _channel;
    private readonly IExecutionClient _client;
    private readonly Action<IExecutionIngressEvent> _postIngress;
    private Task? _runner;
    private CancellationTokenSource? _cts;
    private int _inFlight;
    private int _disposed;

    public ExecutionIoWorker(
        IExecutionClient client,
        Action<IExecutionIngressEvent> postIngress,
        int capacity = 256)
    {
        _client = client;
        _postIngress = postIngress;
        _channel = Channel.CreateBounded<OutboundExecutionIntent>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    public IOutboundExecutionSink Sink { get; private set; } = null!;

    public void Start(CancellationToken cancellationToken)
    {
        Sink = new ChannelOutboundExecutionSink(_channel.Writer);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runner = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
    }

    public async Task CompleteOutboundAsync(CancellationToken cancellationToken)
    {
        _channel.Writer.TryComplete();
        if (_runner is not null)
        {
            try
            {
                await _runner.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _channel.Writer.TryComplete();
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        if (_runner is not null)
        {
            try
            {
                await _runner.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cts?.Dispose();
    }

    public async Task WhenIdleAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2_000; attempt++)
        {
            if (_channel.Reader.Count == 0 && Volatile.Read(ref _inFlight) == 0)
            {
                return;
            }

            await Task.Delay(2, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var intent in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            Interlocked.Increment(ref _inFlight);
            try
            {
                switch (intent)
                {
                    case OutboundSubmitIntent submit:
                        await _client.SubmitOrderAsync(submit.Order, cancellationToken).ConfigureAwait(false);
                        if (_client is ISimulatedExecutionClient)
                        {
                            _postIngress(new BrokerOrderAcceptedIngress(submit.Order.OrderId));
                        }

                        break;
                    case OutboundCancelIntent cancel:
                        await _client.CancelOrderAsync(cancel.OrderId, cancellationToken).ConfigureAwait(false);
                        break;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }
}