namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

/// <summary>Maps broker callbacks to core ingress (worker thread).</summary>
public sealed class FubonNeoIngressRouter
{
    private readonly FubonIngressPublisher _publisher;
    private readonly FubonNeoOrderResultBook _book;
    private readonly Func<OrderId, OrderStatus?> _tryGetCoreStatus;
    private readonly AccountId _accountId;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly Action<IExecutionIngressEvent> _post;

    public FubonNeoIngressRouter(
        FubonIngressPublisher publisher,
        FubonNeoOrderResultBook book,
        Func<OrderId, OrderStatus?> tryGetCoreStatus,
        AccountId accountId,
        Func<UtcNanoseconds> clock,
        Action<IExecutionIngressEvent> post)
    {
        _publisher = publisher;
        _book = book;
        _tryGetCoreStatus = tryGetCoreStatus;
        _accountId = accountId;
        _clock = clock;
        _post = post;
    }

    public void HandleOrderResult(FutOptOrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        _book.Remember(orderId, clientOrderId, result);
        var coreStatus = _tryGetCoreStatus(orderId) ?? OrderStatus.PendingSubmit;
        _ = isChanged;
        _publisher.PublishStatus(
            result.status ?? 0,
            orderId,
            coreStatus,
            result.filledLot ?? 0,
            result.errorMessage);
    }

    public void HandleFill(FutOptFilledData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var clientOrderId = new ClientOrderId(data.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, _accountId, _clock) with { OrderId = orderId };
        var key = FubonNeoFillCodec.BuildDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }
}