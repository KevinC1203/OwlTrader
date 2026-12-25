namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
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
    private readonly IInstrumentSpecificationSource? _specifications;

    public FubonNeoIngressRouter(
        FubonIngressPublisher publisher,
        FubonNeoOrderResultBook book,
        Func<OrderId, OrderStatus?> tryGetCoreStatus,
        AccountId accountId,
        Func<UtcNanoseconds> clock,
        Action<IExecutionIngressEvent> post,
        IInstrumentSpecificationSource? specifications = null)
    {
        _publisher = publisher;
        _book = book;
        _tryGetCoreStatus = tryGetCoreStatus;
        _accountId = accountId;
        _clock = clock;
        _post = post;
        _specifications = specifications;
    }

    public void HandleFutOptOrderResult(FutOptOrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        _book.RememberFutOpt(orderId, clientOrderId, result);
        var coreStatus = _tryGetCoreStatus(orderId) ?? OrderStatus.PendingSubmit;
        _ = isChanged;
        _publisher.PublishStatus(
            result.status ?? 0,
            orderId,
            coreStatus,
            result.filledLot ?? 0,
            result.errorMessage);
    }

    public void HandleStockOrderResult(OrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        _book.RememberStock(orderId, clientOrderId, result);
        var coreStatus = _tryGetCoreStatus(orderId) ?? OrderStatus.PendingSubmit;
        _ = isChanged;
        _publisher.PublishStatus(
            result.status ?? 0,
            orderId,
            coreStatus,
            result.filledQty ?? 0,
            result.errorMessage);
    }

    public void HandleFutOptFill(FutOptFilledData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var clientOrderId = new ClientOrderId(data.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, _accountId, _clock, _specifications) with { OrderId = orderId };
        var key = FubonNeoFillCodec.BuildDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }

    public void HandleStockFill(FilledData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var clientOrderId = new ClientOrderId(data.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, _accountId, _clock) with { OrderId = orderId };
        var key = FubonNeoFillCodec.BuildStockDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }
}