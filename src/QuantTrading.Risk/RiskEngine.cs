namespace QuantTrading.Risk;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class RiskEngine : IRiskEngine
{
    private readonly TradingCache _cache;
    private readonly IAccountRiskLimitsProvider _limitsProvider;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly MarketDataCache? _marketData;
    private readonly Func<TradingSessionKind>? _sessionKind;
    private readonly IMarginRiskSnapshotProvider? _marginProvider;
    private readonly Queue<long> _orderRateTimestampsNs = new();
    private bool _tradingEnabled = true;
    private string? _disabledReason;
    private readonly KillSwitchState _killSwitch = new();

    public RiskEngine(
        TradingCache cache,
        RiskLimits limits,
        Func<UtcNanoseconds> clock,
        MarketDataCache? marketData = null,
        Func<TradingSessionKind>? sessionKind = null,
        IMarginRiskSnapshotProvider? marginProvider = null)
        : this(
            cache,
            new FixedAccountRiskLimitsProvider(limits),
            clock,
            marketData,
            sessionKind,
            marginProvider)
    {
    }

    public RiskEngine(
        TradingCache cache,
        IAccountRiskLimitsProvider limitsProvider,
        Func<UtcNanoseconds> clock,
        MarketDataCache? marketData = null,
        Func<TradingSessionKind>? sessionKind = null,
        IMarginRiskSnapshotProvider? marginProvider = null)
    {
        _cache = cache;
        _limitsProvider = limitsProvider;
        _clock = clock;
        _marketData = marketData;
        _sessionKind = sessionKind;
        _marginProvider = marginProvider;
    }

    public KillSwitchState KillSwitch => _killSwitch;

    public bool TradingEnabled => _tradingEnabled;

    public string? DisabledReason => _disabledReason;

    public RiskCheckResult ValidateOrder(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = _clock();
        var accountId = request.AccountId ?? new AccountId("default");
        var limits = _limitsProvider.GetLimits(accountId);
        if (!_tradingEnabled)
        {
            if (IsKillSwitchFlattenOrder(request)
                && IsReduceOnlyOrder(GetSignedPosition(accountId, request.InstrumentId), request.Side, request.Quantity.Value))
            {
                return RiskCheckResult.Accept(now);
            }

            return RiskCheckResult.Reject("KILL_SWITCH", _disabledReason ?? "Trading disabled.", now);
        }
        var signedPosition = GetSignedPosition(accountId, request.InstrumentId);
        if (IsDailyLossBreached(accountId, limits, _cache) && !IsReduceOnlyOrder(signedPosition, request.Side, request.Quantity.Value))
        {
            return RiskCheckResult.Reject(
                "MAX_DAILY_LOSS",
                "Daily loss limit breached; only reduce-position orders are allowed.",
                now,
                "MaxDailyLossTwd");
        }

        if (!TryConsumeOrderRate(now, limits, out var rateReason))
        {
            return RiskCheckResult.Reject("ORDER_RATE", rateReason, now, "OrderRatePerSecond");
        }

        if (request.Quantity.Value > limits.MaxOrderQuantity)
        {
            return RiskCheckResult.Reject(
                "MAX_ORDER_QTY",
                $"Order quantity {request.Quantity.Value} exceeds limit {limits.MaxOrderQuantity}.",
                now,
                "MaxOrderQuantity");
        }

        var exposure = CalculateSignedExposure(accountId, request.InstrumentId, request.Side, request.Quantity.Value);
        if (Math.Abs(exposure) > limits.MaxNetPosition)
        {
            return RiskCheckResult.Reject(
                "MAX_POSITION",
                $"Projected exposure {exposure} exceeds max net position {limits.MaxNetPosition}.",
                now,
                "MaxNetPosition");
        }

        if (!TryValidateMarginUtilization(accountId, limits, out var marginReason))
        {
            return RiskCheckResult.Reject("MARGIN_UTILIZATION", marginReason, now, "MarginUtilizationMaxPct");
        }

        if (!TryValidateQuoteFreshness(request.InstrumentId, now, limits, out var staleReason))
        {
            return RiskCheckResult.Reject("STALE_QUOTE", staleReason, now);
        }

        return RiskCheckResult.Accept(now);
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
    }

    public void OnPositionEvent(PositionEvent positionEvent)
    {
    }

    public void OnAccountUpdate(AccountSnapshot account)
    {
        _cache.SetAccount(account);
    }

    public void EnableTrading()
    {
        _tradingEnabled = true;
        _disabledReason = null;
        _killSwitch.Reset();
    }

    public void DisableTrading(string reason)
    {
        TripKillSwitch(reason);
    }

    public void TripKillSwitch(string reason, bool recordKillSwitchState = true)
    {
        _disabledReason = reason;
        _tradingEnabled = false;
        if (recordKillSwitchState)
        {
            _killSwitch.Trip(reason);
        }
    }

    public bool IsEntryOrder(OrderRequest request) =>
        !IsReduceOnlyOrder(
            GetSignedPosition(request.AccountId ?? new AccountId("default"), request.InstrumentId),
            request.Side,
            request.Quantity.Value);

    private static bool IsKillSwitchFlattenOrder(OrderRequest request) =>
        request.Tags is not null
        && request.Tags.TryGetValue(KillSwitchFlattenService.FlattenOrderTag, out var v)
        && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);

    public RiskCheckResult ValidateCancelOrder(OrderId orderId)
    {
        var now = _clock();
        return RiskCheckResult.Accept(now);
    }

    private static bool IsDailyLossBreached(
        AccountId accountId,
        RiskLimits limits,
        TradingCache cache)
    {
        if (limits.MaxDailyLossTwd <= 0)
        {
            return false;
        }

        var totalPnl = 0m;
        foreach (var position in cache.GetPositions(accountId))
        {
            totalPnl += position.RealizedPnL.Value + position.UnrealizedPnL.Value;
        }

        return totalPnl <= -limits.MaxDailyLossTwd;
    }

    private static bool IsReduceOnlyOrder(decimal signedPosition, OrderSide side, decimal quantity)
    {
        if (signedPosition == 0 || quantity <= 0)
        {
            return false;
        }

        if (signedPosition > 0 && side == OrderSide.Sell)
        {
            return quantity <= signedPosition;
        }

        if (signedPosition < 0 && side == OrderSide.Buy)
        {
            return quantity <= Math.Abs(signedPosition);
        }

        return false;
    }

    private decimal GetSignedPosition(AccountId accountId, InstrumentId instrumentId)
    {
        var position = _cache.GetPosition(accountId, instrumentId);
        if (position is null)
        {
            return 0;
        }

        return position.Side switch
        {
            PositionSide.Long => position.Quantity.Value,
            PositionSide.Short => -position.Quantity.Value,
            _ => 0,
        };
    }

    private bool TryConsumeOrderRate(UtcNanoseconds now, RiskLimits limits, out string reason)
    {
        reason = string.Empty;
        if (limits.OrderRatePerSecond <= 0)
        {
            return true;
        }

        var windowStart = now.Value - 1_000_000_000L;
        while (_orderRateTimestampsNs.Count > 0 && _orderRateTimestampsNs.Peek() < windowStart)
        {
            _orderRateTimestampsNs.Dequeue();
        }

        var limit = (int)Math.Floor(limits.OrderRatePerSecond);
        if (_orderRateTimestampsNs.Count >= limit)
        {
            reason = $"Order rate exceeds {limit} per second.";
            return false;
        }

        _orderRateTimestampsNs.Enqueue(now.Value);
        return true;
    }

    private bool TryValidateMarginUtilization(AccountId accountId, RiskLimits limits, out string reason)
    {
        reason = string.Empty;
        var snapshot = _marginProvider?.TryGetSnapshot(accountId);
        if (snapshot is null || snapshot.Equity <= 0)
        {
            return true;
        }

        var maxMargin = snapshot.Equity * limits.MarginUtilizationMaxPct / 100m;
        if (snapshot.EstimatedTotalMargin > maxMargin)
        {
            reason =
                $"Estimated margin {snapshot.EstimatedTotalMargin} exceeds "
                + $"{limits.MarginUtilizationMaxPct}% of equity {snapshot.Equity}.";
            return false;
        }

        return true;
    }

    private decimal CalculateSignedExposure(
        AccountId accountId,
        InstrumentId instrumentId,
        OrderSide side,
        decimal orderQuantity)
    {
        var netPosition = GetSignedPosition(accountId, instrumentId);

        decimal openBuyLeaves = 0;
        decimal openSellLeaves = 0;
        foreach (var order in _cache.GetOpenOrders())
        {
            if (order.AccountId != accountId || order.InstrumentId != instrumentId)
            {
                continue;
            }

            if (order.Side == OrderSide.Buy)
            {
                openBuyLeaves += order.LeavesQuantity.Value;
            }
            else if (order.Side == OrderSide.Sell)
            {
                openSellLeaves += order.LeavesQuantity.Value;
            }
        }

        if (side == OrderSide.Buy)
        {
            return netPosition + openBuyLeaves + orderQuantity;
        }

        var shortExposure = Math.Max(0, -netPosition) + openSellLeaves + orderQuantity;
        return shortExposure;
    }

    private bool TryValidateQuoteFreshness(
        InstrumentId instrumentId,
        UtcNanoseconds now,
        RiskLimits limits,
        out string reason)
    {
        reason = string.Empty;
        if (_marketData is null)
        {
            return true;
        }

        var subscribed = _marketData.IsSubscribed(instrumentId, MarketDataType.Trade)
            || _marketData.IsSubscribed(instrumentId, MarketDataType.Quote);
        var trade = _marketData.GetLastTrade(instrumentId);
        var reference = trade?.ReceiveTimestamp ?? _marketData.GetLastQuote(instrumentId)?.ReceiveTimestamp;
        if (reference is null)
        {
            if (!subscribed)
            {
                return true;
            }

            reason = "No market data reference for instrument.";
            return false;
        }

        var ageSeconds = (now.Value - reference.Value.Value) / 1_000_000_000.0;
        var session = _sessionKind?.Invoke() ?? TradingSessionKind.Day;
        var limit = session == TradingSessionKind.Night
            ? limits.StaleQuoteSecondsNight
            : limits.StaleQuoteSecondsDay;
        if (ageSeconds > limit)
        {
            reason = $"Market data age {ageSeconds:F1}s exceeds stale limit {limit}s.";
            return false;
        }

        return true;
    }
}