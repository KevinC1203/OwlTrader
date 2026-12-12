namespace QuantTrading.Execution;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public interface IBrokerOrderQuery
{
    Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
        AccountId accountId,
        ClientOrderId clientOrderId,
        CancellationToken cancellationToken);
}

/// <summary>Bounded retries for Unknown orders (REQ-002 §5).</summary>
public sealed class UnknownOrderReconciliationService
{
    private readonly ExecutionReconciliationOptions _options;
    private readonly IBrokerOrderQuery _query;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public UnknownOrderReconciliationService(
        ExecutionReconciliationOptions options,
        IBrokerOrderQuery query,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _options = options;
        _query = query;
        _delay = delay ?? ((span, ct) => Task.Delay(span, ct));
    }

    public async Task<ReconciliationAttemptResult> ReconcileAsync(
        Order order,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Status != OrderStatus.Unknown)
        {
            return ReconciliationAttemptResult.NotApplicable();
        }

        if (_options.MaxQueryAttempts <= 0 || _options.QueryIntervalMs.Count == 0)
        {
            throw new InvalidOperationException("ExecutionReconciliationOptions requires positive MaxQueryAttempts and intervals.");
        }

        for (var i = 0; i < _options.MaxQueryAttempts; i++)
        {
            if (i > 0)
            {
                var intervalIndex = Math.Min(i - 1, _options.QueryIntervalMs.Count - 1);
                await _delay(TimeSpan.FromMilliseconds(_options.QueryIntervalMs[intervalIndex]), cancellationToken)
                    .ConfigureAwait(false);
            }

            var accountId = order.AccountId ?? new AccountId("default");
            var snapshot = await _query.TryGetByClientOrderIdAsync(accountId, order.ClientOrderId, cancellationToken)
                .ConfigureAwait(false);
            if (snapshot is null)
            {
                continue;
            }

            var plan = OrderReconciliationPlanner.PlanFromSnapshot(order, snapshot);
            if (!plan.StillUnknown && plan.Target is not null)
            {
                return ReconciliationAttemptResult.Resolved(plan.Target.Value, plan.FillQuantityDelta);
            }
        }

        return ReconciliationAttemptResult.Escalate(
            $"Order {order.OrderId.Value} still Unknown after {_options.MaxQueryAttempts} broker queries.");
    }
}

public sealed record ReconciliationAttemptResult(
    bool IsApplicable,
    bool Escalated,
    OrderReconciliationTarget? Target,
    decimal FillQuantityDelta,
    string? Reason)
{
    public static ReconciliationAttemptResult NotApplicable() => new(false, false, null, 0, null);

    public static ReconciliationAttemptResult Resolved(OrderReconciliationTarget target, decimal fillDelta) =>
        new(true, false, target, fillDelta, null);

    public static ReconciliationAttemptResult Escalate(string reason) =>
        new(true, true, null, 0, reason);
}