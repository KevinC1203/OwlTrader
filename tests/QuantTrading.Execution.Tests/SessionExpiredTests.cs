using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Risk;

namespace QuantTrading.Execution.Tests;

public sealed class SessionExpiredTests
{
    [Fact]
    public void REQ002_AC17_SessionExpired_moves_leaves_to_closed()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(100));
        var engine = new ExecutionEngine(cache, risk, static () => new UtcNanoseconds(100));

        var order = new Order
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(5),
            FilledQuantity = new Quantity(2),
            LeavesQuantity = new Quantity(3),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(20_000),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.PartiallyFilled,
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("a1"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        };
        cache.UpsertOrder(order);

        engine.ExpireRodOrdersAtSessionEnd();

        var updated = cache.GetOrder(order.OrderId)!;
        Assert.Equal(OrderStatus.Expired, updated.Status);
        Assert.Equal(0, updated.LeavesQuantity.Value);
        Assert.Equal(3, updated.ClosedQuantity.Value);
    }
}