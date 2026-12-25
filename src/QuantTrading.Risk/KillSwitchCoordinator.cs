namespace QuantTrading.Risk;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;

public sealed class KillSwitchCoordinator
{
    private readonly RiskEngine _risk;
    private readonly KillSwitchFlattenService _flatten;
    private readonly Func<RiskLimits> _limits;
    private readonly Action<string>? _alert;

    public KillSwitchCoordinator(
        RiskEngine risk,
        TradingCache cache,
        Func<SubmitOrderCommand, bool> postSubmit,
        Func<CancelOrderCommand, bool> postCancel,
        Func<UtcNanoseconds> clock,
        Func<RiskLimits> limits,
        Action<string>? alert = null)
    {
        _risk = risk;
        _flatten = new KillSwitchFlattenService(cache, postSubmit, postCancel, clock);
        _limits = limits;
        _alert = alert;
    }

    public KillSwitchState State => _risk.KillSwitch;

    public KillSwitchFlattenResult Trip(string reason)
    {
        _risk.TripKillSwitch(reason);
        KillSwitchFlattenResult result = new(0, []);
        if (_limits().KillSwitchAutoFlatten)
        {
            result = _flatten.FlattenAll(reason);
            _alert?.Invoke(
                $"Kill Switch tripped: {reason}. Canceled {result.CanceledOpenOrders} orders; "
                + $"submitted {result.FlattenOrders.Count} flatten IOC orders.");
        }
        else
        {
            _alert?.Invoke($"Kill Switch tripped: {reason}. Auto-flatten disabled.");
        }

        return result;
    }

    public void Reset()
    {
        _risk.EnableTrading();
    }
}