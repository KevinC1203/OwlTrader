namespace QuantTrading.Execution;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class ExecutionEngine : IExecutionEngine
{
    private readonly TradingCache _cache;
    private readonly IRiskEngine _riskEngine;
    private readonly IExecutionClient? _executionClient;
    private readonly IOutboundExecutionSink? _outboundSink;
    private readonly FillDeduplicator _fillDeduplicator = new();
    private readonly Func<UtcNanoseconds> _clock;
    private readonly Action<OrderEvent>? _publishOrderEvent;
    private readonly Action<Fill>? _onFillAccepted;
    private readonly Action _assertCoreThread;
    private readonly Func<OrderRequest, OrderId>? _orderIdFactory;
    private readonly IInstrumentSpecificationSource? _instrumentSpecifications;
    private readonly IOutrightInstrumentResolver? _outrightResolver;
    private readonly Func<DateOnly>? _tradingDay;
    private readonly Func<TradingSessionKind> _sessionKind;
    private readonly bool _requireVerifiedProducts;
    private readonly IAccountBindingCatalog? _accountCatalog;
    private readonly IOrderExecutionRoutingBook? _routingBook;
    private readonly bool _requireAccountIdOnOrders;

    public ExecutionEngine(
        TradingCache cache,
        IRiskEngine riskEngine,
        Func<UtcNanoseconds> clock,
        Action<OrderEvent>? publishOrderEvent = null,
        Action<Fill>? onFillAccepted = null,
        IExecutionClient? executionClient = null,
        Action? assertCoreThread = null,
        Func<OrderRequest, OrderId>? orderIdFactory = null,
        IOutboundExecutionSink? outboundSink = null,
        IInstrumentSpecificationSource? instrumentSpecifications = null,
        IOutrightInstrumentResolver? outrightResolver = null,
        Func<DateOnly>? tradingDay = null,
        Func<TradingSessionKind>? sessionKind = null,
        bool requireVerifiedProducts = false,
        IAccountBindingCatalog? accountCatalog = null,
        IOrderExecutionRoutingBook? routingBook = null,
        bool requireAccountIdOnOrders = false)
    {
        _assertCoreThread = assertCoreThread ?? (() => { });
        _cache = cache;
        _riskEngine = riskEngine;
        _clock = clock;
        _publishOrderEvent = publishOrderEvent;
        _onFillAccepted = onFillAccepted;
        _executionClient = executionClient;
        _outboundSink = outboundSink;
        _orderIdFactory = orderIdFactory;
        _instrumentSpecifications = instrumentSpecifications;
        _outrightResolver = outrightResolver;
        _tradingDay = tradingDay;
        _sessionKind = sessionKind ?? (() => TradingSessionKind.Day);
        _requireVerifiedProducts = requireVerifiedProducts;
        _accountCatalog = accountCatalog;
        _routingBook = routingBook;
        _requireAccountIdOnOrders = requireAccountIdOnOrders;
    }

    public void SubmitOrder(SubmitOrderCommand command)
    {
        _assertCoreThread();
        ArgumentNullException.ThrowIfNull(command);

        var now = _clock();
        var request = MapOutright(command.Request);

        if (!TryValidateAccountRouting(request, out var routeReason))
        {
            var deniedRoute = CreateInitializedOrder(request, now) with { RejectReason = routeReason };
            ApplyTransition(deniedRoute, OrderStimulus.LocalValidationFailed, now, routeReason);
            return;
        }

        if (!AccountAssetRoutingValidator.TryValidate(request, _accountCatalog, out var assetReason))
        {
            var deniedAsset = CreateInitializedOrder(request, now) with { RejectReason = assetReason };
            ApplyTransition(deniedAsset, OrderStimulus.LocalValidationFailed, now, assetReason);
            return;
        }

        if (!EquityOrderShapeValidator.TryValidate(request, out var equityCode, out var equityReason))
        {
            var fullEquityReason = $"{equityCode}:{equityReason}";
            var deniedEquity = CreateInitializedOrder(request, now) with { RejectReason = fullEquityReason };
            ApplyTransition(deniedEquity, OrderStimulus.LocalValidationFailed, now, fullEquityReason);
            return;
        }

        if (!OrderPreSubmitValidator.TryValidate(
                request,
                out var preCode,
                out var preReason,
                _instrumentSpecifications,
                _sessionKind(),
                _requireVerifiedProducts))
        {
            var denied = CreateInitializedOrder(request, now) with { RejectReason = preReason };
            ApplyTransition(denied, OrderStimulus.LocalValidationFailed, now, preReason);
            return;
        }

        var risk = _riskEngine.ValidateOrder(request);
        if (!risk.IsAccepted)
        {
            var denied = CreateInitializedOrder(request, now);
            denied = denied with { RejectReason = risk.Reason };
            ApplyTransition(denied, OrderStimulus.LocalValidationFailed, now, risk.Reason);
            return;
        }

        var order = CreateInitializedOrder(request, now);
        var pending = ApplyTransition(order, OrderStimulus.SubmittedToBroker, now, null);
        if (pending.Order.Status != OrderStatus.PendingSubmit)
        {
            return;
        }

        DispatchOutboundSubmit(pending.Order);
    }

    public void CancelOrder(CancelOrderCommand command)
    {
        _assertCoreThread();
        ArgumentNullException.ThrowIfNull(command);

        var order = _cache.GetOrder(command.OrderId);
        if (order is null)
        {
            return;
        }

        var now = _clock();
        ApplyTransition(order, OrderStimulus.CancelRequested, now, null);
        if (_routingBook is null || !_routingBook.TryGet(command.OrderId, out var clientId))
        {
            ApplyTransition(order, OrderStimulus.LocalValidationFailed, now, "Cancel routing: unknown execution client for order.");
            return;
        }

        DispatchOutboundCancel(command.OrderId, clientId);
    }

    private void DispatchOutboundSubmit(Order order)
    {
        if (_accountCatalog is not null && order.AccountId is { } accountId
            && _accountCatalog.TryResolve(accountId, out var binding))
        {
            _routingBook?.Remember(order.OrderId, binding.ExecutionClientId);
        }

        if (_outboundSink is not null)
        {
            _outboundSink.EnqueueSubmit(order);
            return;
        }

        _ = _executionClient?.SubmitOrderAsync(order, CancellationToken.None);
    }

    private void DispatchOutboundModify(OrderId orderId, BrokerClientId executionClientId, OrderModification modification)
    {
        if (_outboundSink is not null)
        {
            _outboundSink.EnqueueModify(orderId, executionClientId, modification);
            return;
        }

        if (_executionClient is IExecutionClientWithRoutedModify routed)
        {
            _ = routed.ModifyOrderAsync(orderId, executionClientId, modification, CancellationToken.None);
            return;
        }

        _ = _executionClient?.ModifyOrderAsync(orderId, modification, CancellationToken.None);
    }

    private void DispatchOutboundCancel(OrderId orderId, BrokerClientId executionClientId)
    {
        if (_outboundSink is not null)
        {
            _outboundSink.EnqueueCancel(orderId, executionClientId);
            return;
        }

        if (_executionClient is IExecutionClientWithRoutedCancel routed)
        {
            _ = routed.CancelOrderAsync(orderId, executionClientId, CancellationToken.None);
            return;
        }

        _ = _executionClient?.CancelOrderAsync(orderId, CancellationToken.None);
    }

    private bool TryValidateAccountRouting(OrderRequest request, out string? reason)
    {
        reason = null;
        if (!_requireAccountIdOnOrders)
        {
            return true;
        }

        if (request.AccountId is null)
        {
            reason = "AccountId is required in multi-account live mode.";
            return false;
        }

        if (_accountCatalog is null)
        {
            return true;
        }

        if (!_accountCatalog.TryResolve(request.AccountId.Value, out _))
        {
            reason = $"Unknown account '{request.AccountId.Value}'.";
            return false;
        }

        return true;
    }

    public void ModifyOrder(ModifyOrderCommand command)
    {
        _assertCoreThread();
        ArgumentNullException.ThrowIfNull(command);

        var order = _cache.GetOrder(command.OrderId);
        if (order is null)
        {
            return;
        }

        var now = _clock();
        var modification = OrderModificationValidator.Normalize(order, command.Modification);
        if (!OrderModificationValidator.TryValidate(order, modification, out var code, out var reason))
        {
            EmitEvent(order, OrderEventKind.UpdateRejected, now, $"{code}:{reason}");
            return;
        }

        var riskProbe = OrderModificationValidator.ToRiskProbeRequest(order, modification);
        var risk = _riskEngine.ValidateOrder(riskProbe);
        if (!risk.IsAccepted)
        {
            EmitEvent(order, OrderEventKind.UpdateRejected, now, risk.Reason);
            return;
        }

        var pending = ApplyTransition(order, OrderStimulus.ModifyRequested, now, null);
        if (pending.InvalidTransition || pending.Order.Status != OrderStatus.PendingUpdate)
        {
            return;
        }

        if (_routingBook is null || !_routingBook.TryGet(command.OrderId, out var clientId))
        {
            ApplyTransition(pending.Order, OrderStimulus.ModifyFailed, now, "Modify routing: unknown execution client for order.");
            return;
        }

        DispatchOutboundModify(command.OrderId, clientId, modification);
    }

    public OrderTransitionResult ApplyModifySucceeded(OrderId orderId, OrderModification modification)
    {
        _assertCoreThread();
        var order = _cache.GetOrder(orderId);
        if (order is null)
        {
            throw new InvalidOperationException($"Order {orderId} was not found.");
        }

        var now = _clock();
        var updatedFields = OrderModificationValidator.ApplyModification(order, modification, now);
        var result = ApplyTransition(updatedFields, OrderStimulus.ModifySucceeded, now, null);
        return result;
    }

    public OrderTransitionResult ApplyModifyFailed(OrderId orderId, string? reason = null)
    {
        _assertCoreThread();
        var result = ApplyToCached(orderId, OrderStimulus.ModifyFailed);
        if (reason is not null && _cache.GetOrder(orderId) is { } order)
        {
            _cache.UpsertOrder(order with { RejectReason = reason });
        }

        return result;
    }

    public Order? GetOrder(OrderId orderId) => _cache.GetOrder(orderId);

    public IReadOnlyList<Order> GetOpenOrders() => _cache.GetOpenOrders();

    public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) =>
        _cache.GetOpenOrders().Where(o => o.AccountId == accountId).ToList();

    public IReadOnlyList<Order> GetAllOrders(AccountId accountId) =>
        _cache.GetAllOrders().Where(o => o.AccountId == accountId).ToList();

    public OrderTransitionResult ApplyBrokerAccepted(OrderId orderId)
    {
        _assertCoreThread();
        return ApplyToCached(orderId, OrderStimulus.BrokerAccepted);
    }

    public OrderTransitionResult ApplyBrokerRejected(OrderId orderId, string? reason = null)
    {
        _assertCoreThread();
        var result = ApplyToCached(orderId, OrderStimulus.BrokerRejected);
        if (reason is not null && _cache.GetOrder(orderId) is { } order)
        {
            _cache.UpsertOrder(order with { RejectReason = reason });
        }

        return result;
    }

    public OrderTransitionResult ApplyCancelSucceeded(OrderId orderId) =>
        ApplyToCached(orderId, OrderStimulus.CancelSucceeded);

    public OrderTransitionResult ApplyCancelFailed(OrderId orderId) =>
        ApplyToCached(orderId, OrderStimulus.CancelFailed);

    public OrderTransitionResult ApplyUnknown(OrderId orderId, string? reason = null)
    {
        _assertCoreThread();
        var result = ApplyToCached(orderId, OrderStimulus.DisconnectedOrTimeout);
        if (reason is not null && _cache.GetOrder(orderId) is { } order)
        {
            _cache.UpsertOrder(order with { RejectReason = reason });
        }

        return result;
    }

    public OrderTransitionResult ApplyRemainderCanceled(OrderId orderId) =>
        ApplyToCached(orderId, OrderStimulus.RemainderCanceled);

    public void ApplyReconciliationPlan(OrderId orderId, OrderReconciliationPlanner.Plan plan)
    {
        _assertCoreThread();
        if (plan.FillQuantityDelta > 0)
        {
            ApplyToCached(orderId, OrderStimulus.FillQuantityApplied, plan.FillQuantityDelta);
        }

        var order = _cache.GetOrder(orderId);
        if (order is null || order.Status != OrderStatus.Unknown)
        {
            return;
        }

        if (plan.Target is not null)
        {
            ApplyReconciliationTarget(orderId, plan.Target.Value);
        }
    }

    public OrderTransitionResult ApplyReconciliationTarget(
        OrderId orderId,
        OrderReconciliationTarget target)
    {
        _assertCoreThread();
        var order = _cache.GetOrder(orderId);
        if (order is null)
        {
            throw new InvalidOperationException($"Order {orderId} was not found.");
        }

        return ApplyTransition(
            order,
            OrderStimulus.ReconciliationOutcomeApplied,
            _clock(),
            null,
            fillDelta: 0,
            reconciliationTarget: target);
    }

    public void MarkAllWorkingOrdersUnknown()
    {
        _assertCoreThread();
        foreach (var order in _cache.GetOpenOrders())
        {
            if (order.Status is OrderStatus.Initialized or OrderStatus.Denied)
            {
                continue;
            }

            ApplyToCached(order.OrderId, OrderStimulus.DisconnectedOrTimeout);
        }
    }

    public void ExpireRodOrdersAtSessionEnd()
    {
        _assertCoreThread();
        foreach (var order in _cache.GetOpenOrders())
        {
            if (order.TimeInForce is not (TimeInForce.Day or TimeInForce.GoodTillCanceled))
            {
                continue;
            }

            ApplyToCached(order.OrderId, OrderStimulus.SessionExpired);
        }
    }

    public bool TryApplyFill(Fill fill, string deduplicationKey)
    {
        _assertCoreThread();
        ArgumentNullException.ThrowIfNull(fill);
        if (!_fillDeduplicator.TryRegister(deduplicationKey))
        {
            return false;
        }

        var result = ApplyToCached(fill.OrderId, OrderStimulus.FillQuantityApplied, fill.Quantity.Value);
        if (!result.InvalidTransition)
        {
            _onFillAccepted?.Invoke(fill);
        }

        return !result.InvalidTransition;
    }

    private OrderTransitionResult ApplyToCached(
        OrderId orderId,
        OrderStimulus stimulus,
        decimal fillDelta = 0)
    {
        var order = _cache.GetOrder(orderId);
        if (order is null)
        {
            throw new InvalidOperationException($"Order {orderId} was not found.");
        }

        return ApplyTransition(order, stimulus, _clock(), null, fillDelta);
    }

    private OrderTransitionResult ApplyTransition(
        Order order,
        OrderStimulus stimulus,
        UtcNanoseconds eventTime,
        string? reason = null,
        decimal fillDelta = 0,
        OrderReconciliationTarget? reconciliationTarget = null)
    {
        var result = OrderStateMachine.Apply(order, stimulus, eventTime, fillDelta, reconciliationTarget);
        if (result.InvalidTransition)
        {
            return result;
        }

        if (result.StateChanged || !ReferenceEquals(result.Order, order))
        {
            _cache.UpsertOrder(result.Order);
            if (result.EmittedEventKind is not null)
            {
                EmitEvent(result.Order, result.EmittedEventKind.Value, eventTime, reason);
            }
        }

        return result;
    }

    private void EmitEvent(Order order, OrderEventKind kind, UtcNanoseconds eventTime, string? reason)
    {
        if (_publishOrderEvent is null)
        {
            return;
        }

        var envelope = new EventEnvelope
        {
            EventId = EventId.New(),
            EventTimestampNs = eventTime.Value,
            ReceiveTimestampNs = eventTime.Value,
            Source = "ExecutionEngine",
        };
        _publishOrderEvent.Invoke(new OrderEvent
        {
            Envelope = envelope,
            Kind = kind,
            Order = order,
            Reason = reason,
        });
        _riskEngine.OnOrderEvent(new OrderEvent
        {
            Envelope = envelope,
            Kind = kind,
            Order = order,
            Reason = reason,
        });
    }

    private OrderRequest MapOutright(OrderRequest request)
    {
        if (_outrightResolver is null || _tradingDay is null)
        {
            return request;
        }

        var outright = _outrightResolver.ResolveOutright(request.InstrumentId, _tradingDay());
        return request with { InstrumentId = outright };
    }

    private Order CreateInitializedOrder(OrderRequest request, UtcNanoseconds now)
    {
        return new Order
        {
            OrderId = _orderIdFactory?.Invoke(request) ?? new OrderId(Guid.NewGuid().ToString("N")),
            ClientOrderId = request.ClientOrderId,
            InstrumentId = request.InstrumentId,
            Side = request.Side,
            OrderType = request.OrderType,
            OriginalQuantity = request.Quantity,
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = request.Quantity,
            ClosedQuantity = Quantity.Zero,
            LimitPrice = request.LimitPrice,
            TimeInForce = request.TimeInForce,
            Status = OrderStatus.Initialized,
            StrategyId = request.StrategyId,
            AccountId = request.AccountId,
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
            SecondLeg = request.SecondLeg,
            Tags = request.Tags,
        };
    }
}