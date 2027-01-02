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
    private readonly Func<UtcNanoseconds> _clock;
    private readonly Action<IExecutionIngressEvent> _post;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly IAccountBindingCatalog? _catalog;
    private readonly BrokerClientId? _clientId;

    public FubonNeoIngressRouter(
        FubonIngressPublisher publisher,
        FubonNeoOrderResultBook book,
        Func<OrderId, OrderStatus?> tryGetCoreStatus,
        Func<UtcNanoseconds> clock,
        Action<IExecutionIngressEvent> post,
        IInstrumentSpecificationSource? specifications = null,
        IAccountBindingCatalog? catalog = null,
        BrokerClientId? clientId = null)
    {
        _publisher = publisher;
        _book = book;
        _tryGetCoreStatus = tryGetCoreStatus;
        _clock = clock;
        _post = post;
        _specifications = specifications;
        _catalog = catalog;
        _clientId = clientId;
    }

    private AccountId? ResolveAccountIdForPayload(string? branchNo, string? account, string accountType)
    {
        if (_catalog is null || _clientId is null || string.IsNullOrWhiteSpace(branchNo) || string.IsNullOrWhiteSpace(account))
        {
            return null;
        }

        var payloadKey = FubonNeoAccountKey.FromPayload(branchNo, account, accountType);
        foreach (var b in _catalog.List())
        {
            if (b.ExecutionClientId == _clientId.Value && FubonNeoAccountKey.TryFromBinding(b) is { } key)
            {
                if (key == payloadKey)
                {
                    return b.AccountId;
                }
            }
        }

        return null;
    }

    private bool TryResolvePayloadAccount(
        string? branchNo,
        string? account,
        string accountType,
        out AccountId? payloadAccountId)
    {
        payloadAccountId = null;
        if (_catalog is not null
            && _clientId is not null
            && !string.IsNullOrWhiteSpace(branchNo)
            && !string.IsNullOrWhiteSpace(account))
        {
            payloadAccountId = ResolveAccountIdForPayload(branchNo, account, accountType);
            return payloadAccountId is not null;
        }

        return true;
    }

    private AccountId? ResolveAccountId(
        OrderId orderId,
        ClientOrderId? clientOrderId,
        AccountId? payloadAccountId,
        string? branchNo,
        string? account,
        string accountType)
    {
        if (payloadAccountId.HasValue)
        {
            return payloadAccountId;
        }

        return _book.ResolveAccountId(orderId)
            ?? (clientOrderId.HasValue ? _book.ResolveAccountId(clientOrderId.Value) : null)
            ?? ResolveAccountIdForPayload(branchNo, account, accountType);
    }

    public void HandleFutOptOrderResult(FutOptOrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!TryResolvePayloadAccount(result.branchNo, result.account, "futopt", out var payloadAccountId))
        {
            return;
        }

        if (_book.ResolveOrderId(result.userDef, result.orderNo, FubonBrokerOrderChannel.FutOpt, payloadAccountId) is not { } orderId)
        {
            return;
        }

        var clientOrderId = ResolveClientOrderId(orderId, result.userDef, result.orderNo);
        var accountId = ResolveAccountId(orderId, clientOrderId, payloadAccountId, result.branchNo, result.account, "futopt");
        if (accountId is null)
        {
            return;
        }

        _book.RememberFutOpt(orderId, clientOrderId, accountId.Value, result);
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
        if (!TryResolvePayloadAccount(result.branchNo, result.account, "stock", out var payloadAccountId))
        {
            return;
        }

        if (_book.ResolveOrderId(result.userDef, result.orderNo, FubonBrokerOrderChannel.Stock, payloadAccountId) is not { } orderId)
        {
            return;
        }

        var clientOrderId = ResolveClientOrderId(orderId, result.userDef, result.orderNo);
        var accountId = ResolveAccountId(orderId, clientOrderId, payloadAccountId, result.branchNo, result.account, "stock");
        if (accountId is null)
        {
            return;
        }

        _book.RememberStock(orderId, clientOrderId, accountId.Value, result);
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
        if (!TryResolvePayloadAccount(data.branchNo, data.account, "futopt", out var payloadAccountId))
        {
            return;
        }

        if (_book.ResolveOrderId(data.userDef, data.orderNo, FubonBrokerOrderChannel.FutOpt, payloadAccountId) is not { } orderId)
        {
            return;
        }

        var clientOrderId = TryResolveClientOrderId(orderId, data.userDef);
        var accountId = ResolveAccountId(orderId, clientOrderId, payloadAccountId, data.branchNo, data.account, "futopt");
        if (accountId is null)
        {
            return;
        }

        var trackedInstrument = _book.ResolveInstrumentId(orderId);
        var fill = FubonNeoFillCodec.ToDomainFill(
            data,
            accountId.Value,
            _clock,
            _specifications,
            trackedOrderId: orderId,
            trackedInstrumentId: trackedInstrument);
        var key = FubonNeoFillCodec.BuildDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }

    private ClientOrderId ResolveClientOrderId(OrderId orderId, string? userDef, string? orderNo) =>
        TryResolveClientOrderId(orderId, userDef)
        ?? new ClientOrderId(!string.IsNullOrWhiteSpace(orderNo) ? orderNo.Trim() : orderId.Value);

    private ClientOrderId? TryResolveClientOrderId(OrderId orderId, string? userDef)
    {
        if (!string.IsNullOrWhiteSpace(userDef))
        {
            return new ClientOrderId(userDef.Trim());
        }

        return _book.ResolveClientOrderId(orderId);
    }

    public void HandleStockFill(FilledData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!TryResolvePayloadAccount(data.branchNo, data.account, "stock", out var payloadAccountId))
        {
            return;
        }

        if (_book.ResolveOrderId(data.userDef, data.orderNo, FubonBrokerOrderChannel.Stock, payloadAccountId) is not { } orderId)
        {
            return;
        }

        var clientOrderId = TryResolveClientOrderId(orderId, data.userDef);
        var accountId = ResolveAccountId(orderId, clientOrderId, payloadAccountId, data.branchNo, data.account, "stock");
        if (accountId is null)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, accountId.Value, _clock, trackedOrderId: orderId);
        var key = FubonNeoFillCodec.BuildStockDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }
}