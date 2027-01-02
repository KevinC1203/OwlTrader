namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Abstractions;
using QuantTrading.Domain;
using QuantTrading.Execution;
using DomainOrder = QuantTrading.Domain.Order;

public sealed class FubonNeoExecutionClient : IExecutionClient
{
    private readonly FubonNeoSession _session;
    private readonly IFubonSdkSession _sdk;
    private readonly IAccountBindingCatalog _catalog;
    private readonly BrokerClientId _clientId;
    private readonly FubonBrokerOrderBook _book;
    private readonly FubonIngressPublisher _publisher;
    private readonly FubonNeoIngressRouter _router;
    private readonly FubonNeoTokenBucket _orderBucket;
    private readonly FubonNeoTokenBucket _queryBucket;
    private readonly IInstrumentSpecificationSource? _specifications;
    private readonly Func<DateTime> _taipeiClock;
    private readonly Action<IExecutionIngressEvent> _postIngress;
    private readonly Action<IReadOnlyList<Account>>? _onConnected;
    private static readonly TimeZoneInfo Taipei =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
    private readonly FubonSdkTransientErrorRecovery _recovery;

    public FubonNeoExecutionClient(
        FubonNeoSession session,
        FubonNeoOrderResultBook book,
        FubonIngressPublisher publisher,
        FubonNeoIngressRouter router,
        IAccountBindingCatalog catalog,
        BrokerClientId clientId,
        Action<IExecutionIngressEvent> postIngress,
        IInstrumentSpecificationSource? specifications = null,
        Func<TradingSessionKind>? sessionKind = null,
        Action<string>? onRecoveryCircuitTripped = null,
        Action<IReadOnlyList<Account>>? onConnected = null)
        : this(
            session,
            new FubonNeoSdkSession(session, catalog),
            catalog,
            clientId,
            book,
            publisher,
            router,
            postIngress,
            specifications,
            sessionKind,
            onRecoveryCircuitTripped,
            onConnected)
    {
    }

    internal FubonNeoExecutionClient(
        FubonNeoSession session,
        IFubonSdkSession sdk,
        IAccountBindingCatalog catalog,
        BrokerClientId clientId,
        FubonNeoOrderResultBook book,
        FubonIngressPublisher publisher,
        FubonNeoIngressRouter router,
        Action<IExecutionIngressEvent> postIngress,
        IInstrumentSpecificationSource? specifications,
        Func<TradingSessionKind>? sessionKind,
        Action<string>? onRecoveryCircuitTripped,
        Action<IReadOnlyList<Account>>? onConnected)
    {
        _session = session;
        _sdk = sdk;
        _catalog = catalog;
        _clientId = clientId;
        _book = book;
        _publisher = publisher;
        _router = router;
        _postIngress = postIngress;
        _onConnected = onConnected;
        _specifications = specifications;
        _ = sessionKind;
        _taipeiClock = () => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Taipei);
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
        _onConnected?.Invoke(_session.DiscoveredAccounts);
        _session.WireTradingCallbacks(
            result => _router.HandleFutOptOrderResult(result, isChanged: false),
            result => _router.HandleFutOptOrderResult(result, isChanged: true),
            _router.HandleFutOptFill,
            OnSdkEvent,
            result => _router.HandleStockOrderResult(result, isChanged: false),
            result => _router.HandleStockOrderResult(result, isChanged: true),
            _router.HandleStockFill);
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
        var asset = InstrumentAssetClassifier.Classify(order.InstrumentId);
        if (asset == AssetClass.Stock)
        {
            SubmitStockOrder(order);
            return;
        }

        SubmitFutOptOrder(order);
    }

    public async Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken)
    {
        if (!_book.TryGet(orderId, out var handle) || handle is null)
        {
            handle = await TryResolveFutOptHandleAsync(orderId, cancellationToken).ConfigureAwait(false);
            if (handle is null)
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
        if (handle.Channel == FubonBrokerOrderChannel.Stock)
        {
            var stockResult = handle.Stock!;
            var accountId = _book.ResolveAccountId(orderId)
                ?? throw new InvalidOperationException($"Cancel failed: account routing unknown for order '{orderId.Value}'.");
            var response = _sdk.Stock.CancelOrder(_sdk.ResolveAccount(accountId), stockResult, unblock: false);
            if (response.data is not null)
            {
                var clientId = ResolveClientOrderId(orderId, response.data.userDef, response.data.orderNo);
                _book.RememberStock(orderId, clientId, accountId, response.data);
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
                    response.data.filledQty ?? 0,
                    response.data.errorMessage);
            }

            return;
        }

        var futResult = handle.FutOpt!;
        var cancelAccountId = _book.ResolveAccountId(orderId)
            ?? throw new InvalidOperationException($"Cancel failed: account routing unknown for order '{orderId.Value}'.");
        var futResponse = _sdk.FutOpt.CancelOrder(_sdk.ResolveAccount(cancelAccountId), futResult, unblock: false);
        if (futResponse.data is not null)
        {
            var clientId = ResolveClientOrderId(orderId, futResponse.data.userDef, futResponse.data.orderNo);
            _book.RememberFutOpt(orderId, clientId, cancelAccountId, futResponse.data);
        }

        if (!futResponse.isSuccess)
        {
            _publisher.PublishOutboundFailure(orderId, OrderStatus.PendingCancel, futResponse.message, futResponse.data?.status);
            return;
        }

        if (futResponse.data is not null)
        {
            _publisher.PublishStatus(
                futResponse.data.status ?? 0,
                orderId,
                OrderStatus.PendingCancel,
                futResponse.data.filledLot ?? 0,
                futResponse.data.errorMessage);
        }
    }

    public async Task ModifyOrderAsync(
        OrderId orderId,
        OrderModification modification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modification);
        if (!_book.TryGet(orderId, out var handle) || handle is null)
        {
            handle = await TryResolveFutOptHandleAsync(orderId, cancellationToken).ConfigureAwait(false);
            if (handle is null)
            {
                _postIngress(new BrokerModifyFailedIngress(orderId, "Modify failed: broker order handle is unknown."));
                return;
            }
        }

        await _orderBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (handle.Channel == FubonBrokerOrderChannel.Stock)
        {
            ModifyStock(orderId, handle, modification);
            return;
        }

        ModifyFutOpt(orderId, handle, modification);
    }

    public async Task QueryOpenOrdersAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in BindingsForClient())
        {
            var response = _sdk.FutOpt.GetOrderResults(_sdk.ResolveAccount(binding.AccountId), null);
            if (!response.isSuccess || response.data is null)
            {
                continue;
            }

            foreach (var row in response.data)
            {
                var orderId = _book.ResolveOrderId(
                        row.userDef,
                        row.orderNo,
                        FubonBrokerOrderChannel.FutOpt,
                        binding.AccountId)
                    ?? new OrderId($"broker:{row.orderNo}");
                var clientId = ResolveClientOrderId(orderId, row.userDef, row.orderNo);
                _book.RememberFutOpt(orderId, clientId, binding.AccountId, row);
                _router.HandleFutOptOrderResult(row, isChanged: true);
            }
        }
    }

    private void SubmitFutOptOrder(DomainOrder order)
    {
        if (order.IsSpreadOrder && !_session.EnableLiveCalendarSpreadOrders)
        {
            _postIngress(new BrokerOrderRejectedIngress(
                order.OrderId,
                FubonNeoOrderCodec.CalendarSpreadApprovalRequiredMessage));
            return;
        }

        FutOptOrder futOrder;
        try
        {
            futOrder = FubonNeoOrderCodec.ToFutOptOrder(
                order,
                _sdk.FutOpt,
                _specifications,
                _taipeiClock,
                allowCalendarSpreadOrders: _session.EnableLiveCalendarSpreadOrders);
        }
        catch (InvalidOperationException ex)
        {
            _publisher.PublishOutboundFailure(order.OrderId, order.Status, ex.Message, brokerStatus: null);
            return;
        }

        if (!order.AccountId.HasValue)
        {
            _publisher.PublishOutboundFailure(order.OrderId, order.Status, "Order is missing AccountId", brokerStatus: null);
            return;
        }

        var sdkAccount = _sdk.ResolveAccount(order.AccountId.Value);
        _book.RememberPendingOrder(order.OrderId, order.ClientOrderId, order.InstrumentId);
        var response = _sdk.FutOpt.PlaceOrder(sdkAccount, futOrder, unblock: false);
        if (response.data is not null)
        {
            _book.RememberFutOpt(order.OrderId, order.ClientOrderId, order.AccountId.Value, response.data);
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

    private void SubmitStockOrder(DomainOrder order)
    {
        FubonNeo.Sdk.Order stockOrder;
        try
        {
            stockOrder = FubonNeoStockOrderCodec.ToStockOrder(order);
        }
        catch (InvalidOperationException ex)
        {
            _publisher.PublishOutboundFailure(order.OrderId, order.Status, ex.Message, brokerStatus: null);
            return;
        }

        if (!order.AccountId.HasValue)
        {
            _publisher.PublishOutboundFailure(order.OrderId, order.Status, "Order is missing AccountId", brokerStatus: null);
            return;
        }

        var sdkAccount = _sdk.ResolveAccount(order.AccountId.Value);
        _book.RememberPendingOrder(order.OrderId, order.ClientOrderId);
        var response = _sdk.Stock.PlaceOrder(sdkAccount, stockOrder, unblock: false);
        if (response.data is not null)
        {
            _book.RememberStock(order.OrderId, order.ClientOrderId, order.AccountId.Value, response.data);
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
            response.data.filledQty ?? 0,
            response.data.errorMessage);
    }

    private void ModifyFutOpt(OrderId orderId, FubonBrokerOrderHandle handle, OrderModification modification)
    {
        var brokerResult = handle.FutOpt!;
        var routeAccountId = _book.ResolveAccountId(orderId)
            ?? throw new InvalidOperationException($"Modify failed: account routing unknown for order '{orderId.Value}'.");
        var sdkAccount = _sdk.ResolveAccount(routeAccountId);
        var wantsPrice = modification.NewLimitPrice is not null;
        var wantsQty = modification.NewQuantity is not null;
        if (!FubonNeoModifySequence.TryRunPriceThenQuantity(
                wantsPrice,
                () =>
                {
                    var priceString = modification.NewLimitPrice!.Value.Value.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                    var modifyObj = _sdk.FutOpt.MakeModifyPriceObj(brokerResult, priceString, null);
                    var response = _sdk.FutOpt.ModifyPrice(sdkAccount, modifyObj, unblock: false);
                    if (response.data is not null)
                    {
                        _book.RememberFutOpt(
                            orderId,
                            ResolveClientOrderId(orderId, response.data.userDef, response.data.orderNo),
                            routeAccountId,
                            response.data);
                    }

                    return response;
                },
                wantsQty,
                () =>
                {
                    var newAfterLot = (long)modification.NewQuantity!.Value.Value;
                    var modifyLot = _sdk.FutOpt.MakeModifyLotObj(brokerResult, newAfterLot);
                    var response = _sdk.FutOpt.ModifyLot(sdkAccount, modifyLot, unblock: false);
                    if (response.data is not null)
                    {
                        _book.RememberFutOpt(
                            orderId,
                            ResolveClientOrderId(orderId, response.data.userDef, response.data.orderNo),
                            routeAccountId,
                            response.data);
                    }

                    return response;
                },
                static response => response.isSuccess && response.data is not null,
                out var lastResponse,
                out var failureMessage))
        {
            _postIngress(new BrokerModifyFailedIngress(
                orderId,
                lastResponse is null ? failureMessage : lastResponse.message ?? failureMessage));
            return;
        }

        _postIngress(new BrokerModifySucceededIngress(orderId, modification));
        _publisher.PublishStatus(
            lastResponse!.data!.status ?? 0,
            orderId,
            OrderStatus.PendingUpdate,
            lastResponse.data.filledLot ?? 0,
            lastResponse.data.errorMessage);
    }

    private void ModifyStock(OrderId orderId, FubonBrokerOrderHandle handle, OrderModification modification)
    {
        var brokerResult = handle.Stock!;
        var routeAccountId = _book.ResolveAccountId(orderId)
            ?? throw new InvalidOperationException($"Modify failed: account routing unknown for order '{orderId.Value}'.");
        var sdkAccount = _sdk.ResolveAccount(routeAccountId);
        var wantsPrice = modification.NewLimitPrice is not null;
        var wantsQty = modification.NewQuantity is not null;
        if (!FubonNeoModifySequence.TryRunPriceThenQuantity(
                wantsPrice,
                () =>
                {
                    var priceString = modification.NewLimitPrice!.Value.Value.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                    var modifyObj = _sdk.Stock.MakeModifyPriceObj(brokerResult, priceString, null);
                    var response = _sdk.Stock.ModifyPrice(sdkAccount, modifyObj, unblock: false);
                    if (response.data is not null)
                    {
                        _book.RememberStock(
                            orderId,
                            ResolveClientOrderId(orderId, response.data.userDef, response.data.orderNo),
                            routeAccountId,
                            response.data);
                    }

                    return response;
                },
                wantsQty,
                () =>
                {
                    var modifyQty = _sdk.Stock.MakeModifyQuantityObj(brokerResult, (long)modification.NewQuantity!.Value.Value);
                    var response = _sdk.Stock.ModifyQuantity(sdkAccount, modifyQty, unblock: false);
                    if (response.data is not null)
                    {
                        _book.RememberStock(
                            orderId,
                            ResolveClientOrderId(orderId, response.data.userDef, response.data.orderNo),
                            routeAccountId,
                            response.data);
                    }

                    return response;
                },
                static response => response.isSuccess && response.data is not null,
                out var lastResponse,
                out var failureMessage))
        {
            _postIngress(new BrokerModifyFailedIngress(
                orderId,
                lastResponse is null ? failureMessage : lastResponse.message ?? failureMessage));
            return;
        }

        _postIngress(new BrokerModifySucceededIngress(orderId, modification));
    }

    private async Task<FubonBrokerOrderHandle?> TryResolveFutOptHandleAsync(
        OrderId orderId,
        CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in BindingsForClient())
        {
            var response = _sdk.FutOpt.GetOrderResults(_sdk.ResolveAccount(binding.AccountId), null);
            if (!response.isSuccess || response.data is null)
            {
                continue;
            }

            foreach (var row in response.data)
            {
                var resolved = _book.ResolveOrderId(
                    row.userDef,
                    row.orderNo,
                    FubonBrokerOrderChannel.FutOpt,
                    binding.AccountId);
                var match = string.Equals(row.orderNo, orderId.Value, StringComparison.Ordinal)
                    || string.Equals(row.userDef, orderId.Value, StringComparison.Ordinal)
                    || resolved?.Value == orderId.Value;
                if (!match)
                {
                    continue;
                }

                var clientId = ResolveClientOrderId(orderId, row.userDef, row.orderNo);
                _book.RememberFutOpt(orderId, clientId, binding.AccountId, row);
                return new FubonBrokerOrderHandle { Channel = FubonBrokerOrderChannel.FutOpt, FutOpt = row };
            }
        }

        return null;
    }

    public async Task QueryPositionsAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in BindingsForClient())
        {
            var sdkAccount = _sdk.ResolveAccount(binding.AccountId);
            if (IsStockAccount(sdkAccount))
            {
                _ = _session.Sdk.Accounting.Inventories(sdkAccount);
            }
            else
            {
                _ = _session.Sdk.FutOptAccounting.QueryHybridPosition(sdkAccount);
            }
        }
    }

    public async Task QueryAccountAsync(CancellationToken cancellationToken)
    {
        await _queryBucket.WaitAsync(cancellationToken).ConfigureAwait(false);
        foreach (var binding in BindingsForClient())
        {
            var sdkAccount = _sdk.ResolveAccount(binding.AccountId);
            if (!IsStockAccount(sdkAccount))
            {
                _ = _session.Sdk.FutOptAccounting.QueryMarginEquity(sdkAccount);
            }
        }
    }

    private ClientOrderId ResolveClientOrderId(OrderId orderId, string? userDef, string? orderNo)
    {
        if (!string.IsNullOrWhiteSpace(userDef))
        {
            return new ClientOrderId(userDef.Trim());
        }

        return _book.ResolveClientOrderId(orderId)
            ?? new ClientOrderId(!string.IsNullOrWhiteSpace(orderNo) ? orderNo.Trim() : orderId.Value);
    }

    private IEnumerable<TradingAccountBinding> BindingsForClient() =>
        _catalog.List().Where(binding => binding.ExecutionClientId == _clientId);

    private static bool IsStockAccount(Account account) =>
        account.accountType.Equals("stock", StringComparison.OrdinalIgnoreCase);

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