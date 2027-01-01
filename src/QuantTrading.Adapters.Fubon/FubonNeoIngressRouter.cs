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
    private readonly AccountId _fallbackAccountId;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly Action<IExecutionIngressEvent> _post;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly IAccountBindingCatalog? _catalog;
    private readonly BrokerClientId? _clientId;

    public FubonNeoIngressRouter(
        FubonIngressPublisher publisher,
        FubonNeoOrderResultBook book,
        Func<OrderId, OrderStatus?> tryGetCoreStatus,
        AccountId fallbackAccountId,
        Func<UtcNanoseconds> clock,
        Action<IExecutionIngressEvent> post,
        IInstrumentSpecificationSource? specifications = null,
        IAccountBindingCatalog? catalog = null,
        BrokerClientId? clientId = null)
    {
        _publisher = publisher;
        _book = book;
        _tryGetCoreStatus = tryGetCoreStatus;
        _fallbackAccountId = fallbackAccountId;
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

        foreach (var b in _catalog.List())
        {
            if (b.ExecutionClientId == _clientId.Value &&
                string.Equals(b.FubonBranchNo, branchNo, StringComparison.Ordinal) &&
                string.Equals(b.FubonAccountNumber, account, StringComparison.Ordinal) &&
                (string.Equals(b.FubonAccountType, accountType, StringComparison.OrdinalIgnoreCase) ||
                 (string.Equals(b.FubonAccountType, "F", StringComparison.OrdinalIgnoreCase) && string.Equals(accountType, "futopt", StringComparison.OrdinalIgnoreCase))))
            {
                return b.AccountId;
            }
        }

        return null;
    }

    public void HandleFutOptOrderResult(FutOptOrderResult result, bool isChanged)
    {
        ArgumentNullException.ThrowIfNull(result);
        var clientOrderId = new ClientOrderId(result.userDef ?? string.Empty);
        if (_book.ResolveOrderId(clientOrderId) is not { } orderId)
        {
            return;
        }

        var accountId = _book.ResolveAccountId(clientOrderId) ?? ResolveAccountIdForPayload(result.branchNo, result.account, "futopt") ?? _fallbackAccountId;
        _book.RememberFutOpt(orderId, clientOrderId, accountId, result);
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

        var accountId = _book.ResolveAccountId(clientOrderId) ?? ResolveAccountIdForPayload(result.branchNo, result.account, "stock") ?? _fallbackAccountId;
        _book.RememberStock(orderId, clientOrderId, accountId, result);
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

        var accountId = _book.ResolveAccountId(clientOrderId) ?? ResolveAccountIdForPayload(data.branchNo, data.account, "futopt") ?? _fallbackAccountId;
        var fill = FubonNeoFillCodec.ToDomainFill(data, accountId, _clock, _specifications) with { OrderId = orderId };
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

        var accountId = _book.ResolveAccountId(clientOrderId) ?? ResolveAccountIdForPayload(data.branchNo, data.account, "stock") ?? _fallbackAccountId;
        var fill = FubonNeoFillCodec.ToDomainFill(data, accountId, _clock) with { OrderId = orderId };
        var key = FubonNeoFillCodec.BuildStockDeduplicationKey(data);
        _post(new BrokerFillReceivedIngress(fill, key));
    }
}