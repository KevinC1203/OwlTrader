namespace QuantTrading.Risk;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class RiskEngine : IRiskEngine
{
    private readonly TradingCache _cache;
    private readonly RiskLimits _limits;
    private readonly Func<UtcNanoseconds> _clock;
    private readonly MarketDataCache? _marketData;
    private readonly Func<TradingSessionKind>? _sessionKind;
    private bool _tradingEnabled = true;
    private string? _disabledReason;

    public RiskEngine(
        TradingCache cache,
        RiskLimits limits,
        Func<UtcNanoseconds> clock,
        MarketDataCache? marketData = null,
        Func<TradingSessionKind>? sessionKind = null)
    {
        _cache = cache;
        _limits = limits;
        _clock = clock;
        _marketData = marketData;
        _sessionKind = sessionKind;
    }

    public RiskCheckResult ValidateOrder(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = _clock();
        if (!_tradingEnabled)
        {
            return RiskCheckResult.Reject("KILL_SWITCH", _disabledReason ?? "Trading disabled.", now);
        }

        if (request.Quantity.Value > _limits.MaxOrderQuantity)
        {
            return RiskCheckResult.Reject(
                "MAX_ORDER_QTY",
                $"Order quantity {request.Quantity.Value} exceeds limit {_limits.MaxOrderQuantity}.",
                now,
                "MaxOrderQuantity");
        }

        var accountId = request.AccountId ?? new AccountId("default");
        var exposure = CalculateSignedExposure(accountId, request.InstrumentId, request.Side, request.Quantity.Value);
        if (Math.Abs(exposure) > _limits.MaxNetPosition)
        {
            return RiskCheckResult.Reject(
                "MAX_POSITION",
                $"Projected exposure {exposure} exceeds max net position {_limits.MaxNetPosition}.",
                now,
                "MaxNetPosition");
        }

        if (!TryValidateQuoteFreshness(request.InstrumentId, now, out var staleReason))
        {
            return RiskCheckResult.Reject("STALE_QUOTE", staleReason, now);
        }

        return RiskCheckResult.Accept(now);
    }

    public void OnOrderEvent(OrderEvent orderEvent)
    {
        // Reserved for rolling limits and audit hooks.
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
    }

    public void DisableTrading(string reason)
    {
        _disabledReason = reason;
        _tradingEnabled = false;
    }

    public RiskCheckResult ValidateCancelOrder(OrderId orderId)
    {
        var now = _clock();
        if (!_tradingEnabled)
        {
            return RiskCheckResult.Accept(now);
        }

        return RiskCheckResult.Accept(now);
    }

    private decimal CalculateSignedExposure(
        AccountId accountId,
        InstrumentId instrumentId,
        OrderSide side,
        decimal orderQuantity)
    {
        var position = _cache.GetPosition(accountId, instrumentId);
        var netPosition = position?.Quantity.Value ?? 0;
        if (position?.Side == PositionSide.Short && netPosition > 0)
        {
            netPosition = -netPosition;
        }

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

    private bool TryValidateQuoteFreshness(InstrumentId instrumentId, UtcNanoseconds now, out string reason)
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
            ? _limits.StaleQuoteSecondsNight
            : _limits.StaleQuoteSecondsDay;
        if (ageSeconds > limit)
        {
            reason = $"Market data age {ageSeconds:F1}s exceeds stale limit {limit}s.";
            return false;
        }

        return true;
    }
}