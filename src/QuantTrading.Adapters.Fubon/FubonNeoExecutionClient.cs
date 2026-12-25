namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using DomainOrder = QuantTrading.Domain.Order;
using QuantTrading.Domain;

public sealed class FubonNeoExecutionClient : IExecutionClient
{
    private readonly FubonNeoSession _session;
    private readonly FubonNeoOrderResultBook _book;
    private readonly FubonIngressPublisher _publisher;
    private readonly FubonNeoIngressRouter _router;
    private readonly FubonNeoTokenBucket _orderBucket;
    private readonly FubonNeoTokenBucket _queryBucket;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly Func<TradingSessionKind> _sessionKind;
    private readonly Action<IExecutionIngressEvent> _postIngress;
    private readonly FubonSdkTransientErrorRecovery _recovery;

    public FubonNeoExecutionClient(
        FubonNeoSession session,
        FubonNeoOrderResultBook book,
        FubonIngressPublisher publisher,
        FubonNeoIngressRouter router,
        Action<IExecutionIngressEvent> postIngress,
        IInstrumentSpecificationSource? specifications = null,
        Func<TradingSessionKind>? sessionKind = null,
        Action<string>? onRecoveryCircuitTripped = null)
    {
        _session = session;
        _book = book;
        _publisher = publisher;
        _router = router;
        _postIngress = postIngress;
        _specifications = specifications;
        _sessionKind = sessionKind ?? (() => TradingSessionKind.Day);
        _orderBucket = new FubonNeoTokenBucket(FubonNeoCapabilities.ReportedOrderRatePerSecond);
        _queryBucket = new FubonNeoTokenBucket(FubonNeoCapabilities.ReportedAccountQueryRatePerSecond);
        _recovery = new FubonSdkTransientErrorRecovery(
            async ct =>
            {
                if (!await _session.TryReconnectAsync(ct).ConfigureAwait(false))
                {
                    return false;
                }

                await ConnectAsync(ct).ConfigureAwait(false);
                return true;
            },
            reason =>
            {
                _postIngress(new BrokerConnectionLostIngress(reason));
                onRecoveryCircuitTripped?.Invoke(reason);
            });
    }

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _session.Connect();
        _session.WireTradingCallbacks(
            result => _router.HandleOrderResult(result, isChanged: false),
            result => _router.HandleOrderResult(result, isChanged: true),
            _router.HandleFill,
            OnSdkEvent);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        _session.Disconnect();
        return Task.CompletedTask;
    }

    public async Task SubmitOrderAsync(DomainOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        await _orderBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var futOrder = FubonNeoOrderCodec.ToFutOptOrder(
            order,
            _session.Sdk.FutOpt,
            _specifications,
            _sessionKind);
        var response = _session.Sdk.FutOpt.PlaceOrder(_session.Account, futOrder, unblock: false);
        if (response.data is not null)
        {
            _book.Remember(order.OrderId, order.ClientOrderId, response.data);
        }

        if (!response.isSuccess || response.data is null)
        {
            _publisher.PublishOutboundFailure(order.OrderId, order.Status, response.message, response.data?.status);
            return;
        }

        _publisher.PublishStatus(
            response.data.status ?? 0,
            order.OrderId,
            order.Status,
            response.data.filledLot ?? 0,
            response.data.errorMessage);
    }

    public async Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken)
    {
        if (!_book.TryGet(orderId, out var brokerResult) || brokerResult is null)
        {
            brokerResult = await TryResolveBrokerResultAsync(orderId, cancellationToken).ConfigureAwait(false);
            if (brokerResult is null)
            {
                _publisher.PublishOutboundFailure(
                    orderId,
                    OrderStatus.PendingCancel,
                    "Cancel failed: broker order handle is unknown.",
                    brokerStatus: null);
                return;
            }
        }

        await _orderBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOpt.CancelOrder(_session.Account, brokerResult, unblock: false);
        if (response.data is not null)
        {
            var clientId = new ClientOrderId(response.data.userDef ?? string.Empty);
            _book.Remember(orderId, clientId, response.data);
        }

        if (!response.isSuccess)
        {
            _publisher.PublishOutboundFailure(orderId, OrderStatus.PendingCancel, response.message, response.data?.status);
            return;
        }

        if (response.data is not null)
        {
            _publisher.PublishStatus(
                response.data.status ?? 0,
                orderId,
                OrderStatus.PendingCancel,
                response.data.filledLot ?? 0,
                response.data.errorMessage);
        }
    }

    public Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken) =>
        Task.FromException(new NotSupportedException("Fubon amend is out of MVP scope."));

    public async Task QueryOpenOrdersAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOpt.GetOrderResults(_session.Account, null);
        if (!response.isSuccess || response.data is null)
        {
            return;
        }

        foreach (var row in response.data)
        {
            var clientId = new ClientOrderId(row.userDef ?? string.Empty);
            var orderId = _book.ResolveOrderId(clientId) ?? new OrderId($"broker:{row.orderNo}");
            _book.Remember(orderId, clientId, row);
            _router.HandleOrderResult(row, isChanged: true);
        }
    }

    private async Task<FutOptOrderResult?> TryResolveBrokerResultAsync(
        OrderId orderId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        var response = _session.Sdk.FutOpt.GetOrderResults(_session.Account, null);
        if (!response.isSuccess || response.data is null)
        {
            return null;
        }

        foreach (var row in response.data)
        {
            var clientId = new ClientOrderId(row.userDef ?? string.Empty);
            var match = string.Equals(row.orderNo, orderId.Value, StringComparison.Ordinal)
                || string.Equals(clientId.Value, orderId.Value, StringComparison.Ordinal)
                || _book.ResolveOrderId(clientId)?.Value == orderId.Value;
            if (!match)
            {
                continue;
            }

            _book.Remember(orderId, clientId, row);
            return row;
        }

        return null;
    }

    public async Task QueryPositionsAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        _ = _session.Sdk.FutOptAccounting.QuerySinglePosition(_session.Account);
    }

    public async Task QueryAccountAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        _ = _session.Sdk.FutOptAccounting.QueryMarginEquity(_session.Account);
    }

    private void OnSdkEvent(string code, string message)
    {
        if (code is not ("300" or "301" or "302" or "303" or "304"))
        {
            return;
        }

        if (_recovery.IsCircuitOpen)
        {
            _postIngress(new BrokerConnectionLostIngress($"{code}:{message}"));
            return;
        }

        _recovery.ScheduleRecovery(code, message);
    }
}