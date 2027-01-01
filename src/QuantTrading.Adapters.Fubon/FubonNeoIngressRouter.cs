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

    private AccountId? ResolveAccountId(
        ClientOrderId clientOrderId,
        string? branchNo,
        string? account,
        string accountType)
    {
        if (_catalog is not null
            && _clientId is not null
            && !string.IsNullOrWhiteSpace(branchNo)
            && !string.IsNullOrWhiteSpace(account))
        {
            return ResolveAccountIdForPayload(branchNo, account, accountType);
        }

        return _book.ResolveAccountId(clientOrderId)
            ?? ResolveAccountIdForPayload(branchNo, account, accountType);
    }

    public void HandleFutOptOrderResult(FutOptOrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var accountId = ResolveAccountId(clientOrderId, result.branchNo, result.account, "futopt");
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
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var accountId = ResolveAccountId(clientOrderId, result.branchNo, result.account, "stock");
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
        var clientOrderId = new ClientOrderId(data.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var accountId = ResolveAccountId(clientOrderId, data.branchNo, data.account, "futopt");
        if (accountId is null)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, accountId.Value, _clock, _specifications) with { OrderId = orderId };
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

        var accountId = ResolveAccountId(clientOrderId, data.branchNo, data.account, "stock");
        if (accountId is null)
        {
            return;
        }

        var fill = FubonNeoFillCodec.ToDomainFill(data, accountId.Value, _clock) with { OrderId = orderId };
        var key = FubonNeoFillCodec.BuildStockDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }
}