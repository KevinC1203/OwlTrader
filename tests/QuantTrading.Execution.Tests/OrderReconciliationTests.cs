namespace QuantTrading.Execution.Tests;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class OrderReconciliationTests
{
    private static readonly UtcNanoseconds Now = new(1);

    [Fact]
    public void REQ008_STM_STM022_Reconciliation_from_Unknown_to_Filled()
    {
        var order = SampleOrder(OrderStatus.Unknown, filled: 0, leaves: 5);
        var snapshot = new BrokerOrderSnapshot
        {
            ClientOrderId = order.ClientOrderId,
            BrokerStatus = 50,
            BrokerFilledLot = 5,
        };
        var plan = OrderReconciliationPlanner.PlanFromSnapshot(order, snapshot);
        Assert.False(plan.StillUnknown);
        Assert.Equal(OrderReconciliationTarget.Filled, plan.Target);
        Assert.Equal(5, plan.FillQuantityDelta);
    }

    [Fact]
    public void REQ002_AC11_Reconciliation_applies_fill_then_Filled_on_engine()
    {
        var cache = new TradingCache();
        var limits = new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 };
        var engine = new ExecutionEngine(cache, new RiskEngine(cache, limits, () => Now), () => Now);
        var order = SampleOrder(OrderStatus.Unknown, filled: 0, leaves: 5);
        cache.UpsertOrder(order);

        engine.ApplyReconciliationPlan(
            order.OrderId,
            new OrderReconciliationPlanner.Plan(
                OrderReconciliationTarget.Filled,
                5,
                false,
                null));

        var updated = engine.GetOrder(order.OrderId);
        Assert.NotNull(updated);
        Assert.Equal(OrderStatus.Filled, updated!.Status);
        Assert.Equal(5, updated.FilledQuantity.Value);
        Assert.Equal(0, updated.LeavesQuantity.Value);
    }

    [Fact]
    public async Task REQ002_AC10_Unknown_order_escalates_after_bounded_queries()
    {
        var order = SampleOrder(OrderStatus.Unknown, filled: 0, leaves: 5);
        var options = ExecutionReconciliationOptions.GovernanceDefault;
        var query = new StubBrokerOrderQuery((_, _) => Task.FromResult<BrokerOrderSnapshot?>(null));
        var delays = new List<TimeSpan>();
        var service = new UnknownOrderReconciliationService(
            options,
            query,
            (span, _) =>
            {
                delays.Add(span);
                return Task.CompletedTask;
            });

        var result = await service.ReconcileAsync(order, CancellationToken.None).ConfigureAwait(true);
        Assert.True(result.Escalated);
        Assert.Equal(2, delays.Count);
        Assert.Equal(500, delays[0].TotalMilliseconds);
        Assert.Equal(1000, delays[1].TotalMilliseconds);
    }

    [Fact]
    public void REQ002_STM_STM018_Timeout_moves_PendingSubmit_to_Unknown()
    {
        var order = SampleOrder(OrderStatus.PendingSubmit, filled: 0, leaves: 5);
        var result = OrderStateMachine.Apply(order, OrderStimulus.DisconnectedOrTimeout, Now);
        Assert.Equal(OrderStatus.Unknown, result.Order.Status);
    }

    private static Order SampleOrder(OrderStatus status, decimal filled, decimal leaves) =>
        new()
        {
            OrderId = new OrderId("o-rc"),
            ClientOrderId = new ClientOrderId("rc1"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(5),
            FilledQuantity = new Quantity(filled),
            LeavesQuantity = new Quantity(leaves),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = status,
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            CreatedTimestamp = Now,
            UpdatedTimestamp = Now,
        };

    private sealed class StubBrokerOrderQuery(Func<AccountId, ClientOrderId, Task<BrokerOrderSnapshot?>> handler) : IBrokerOrderQuery
    {
        public Task<BrokerOrderSnapshot?> TryGetByClientOrderIdAsync(
            AccountId accountId,
            ClientOrderId clientOrderId,
            CancellationToken cancellationToken) =>
            handler(accountId, clientOrderId);
    }
}