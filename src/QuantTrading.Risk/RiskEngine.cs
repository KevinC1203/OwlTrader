namespace QuantTrading.Risk;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class RiskEngine : IRiskEngine
{
    private readonly TradingCache _cache;
    private readonly RiskLimits _limits;
    private readonly Func<UtcNanoseconds> _clock;
    private bool _tradingEnabled = true;
    private string? _disabledReason;

    public RiskEngine(TradingCache cache, RiskLimits limits, Func<UtcNanoseconds> clock)
    {
        _cache = cache;
        _limits = limits;
        _clock = clock;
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
}