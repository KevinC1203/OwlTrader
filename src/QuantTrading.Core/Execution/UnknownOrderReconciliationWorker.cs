namespace QuantTrading.Core.Execution;

using System.Threading.Channels;
using QuantTrading.Domain;
using QuantTrading.Execution;

/// <summary>Runs bounded broker queries off the Trading Core thread and posts reconciliation ingress.</summary>
public sealed class UnknownOrderReconciliationWorker : IAsyncDisposable
{
    private readonly Channel<UnknownReconciliationJob> _channel;
    private readonly UnknownOrderReconciliationService _service;
    private readonly Action<IExecutionIngressEvent> _postIngress;
    private readonly Task _runner;
    private readonly CancellationTokenSource _cts = new();

    public UnknownOrderReconciliationWorker(
        UnknownOrderReconciliationService service,
        Action<IExecutionIngressEvent> postIngress,
        int capacity = 128)
    {
        _service = service;
        _postIngress = postIngress;
        _channel = Channel.CreateBounded<UnknownReconciliationJob>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        _runner = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Enqueue(UnknownReconciliationJob job) =>
        _channel.Writer.TryWrite(job);

    public async ValueTask DisposeAsync()
    {
        _channel.Writer.TryComplete();
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await _runner.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var job in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var result = await _service.ReconcileAsync(job.ToOrder(), cancellationToken).ConfigureAwait(false);
            if (!result.IsApplicable)
            {
                continue;
            }

            if (result.Escalated)
            {
                _postIngress(new OrderReconciliationEscalatedIngress(job.OrderId, result.Reason ?? "Reconciliation escalated."));
                continue;
            }

            _postIngress(new BrokerOrderReconciliationResultIngress(
                job.OrderId,
                result.Target,
                result.FillQuantityDelta,
                false,
                null));
        }
    }
}

public readonly record struct UnknownReconciliationJob(
    OrderId OrderId,
    ClientOrderId ClientOrderId,
    decimal OriginalQuantity,
    decimal FilledQuantity,
    decimal LeavesQuantity,
    decimal ClosedQuantity)
{
    public Order ToOrder() =>
        new()
        {
            OrderId = OrderId,
            ClientOrderId = ClientOrderId,
            InstrumentId = new InstrumentId("reconcile-placeholder"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(OriginalQuantity),
            FilledQuantity = new Quantity(FilledQuantity),
            LeavesQuantity = new Quantity(LeavesQuantity),
            ClosedQuantity = new Quantity(ClosedQuantity),
            LimitPrice = new Price(1),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Unknown,
            StrategyId = new StrategyId("reconcile"),
            AccountId = new AccountId("reconcile"),
            CreatedTimestamp = new UtcNanoseconds(0),
            UpdatedTimestamp = new UtcNanoseconds(0),
        };
}