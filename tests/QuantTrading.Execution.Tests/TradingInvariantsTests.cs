namespace QuantTrading.Execution.Tests;

using QuantTrading.Domain;

public sealed class TradingInvariantsTests
{
  // Satisfies INV-ORD-1 and INV-ORD-2
    [Fact]
    public void REQ009_INV_ORD_1_quantity_identity_holds_after_transition()
    {
        var order = new Order
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(5),
            FilledQuantity = new Quantity(2),
            LeavesQuantity = new Quantity(3),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.PartiallyFilled,
            StrategyId = new StrategyId("s1"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(2),
        };

        TradingInvariants.AssertInvOrd1AndOrd2(order);
    }

    [Fact]
    public void REQ009_INV_FILL_1_deduplicator_rejects_second_apply()
    {
        var dedup = new FillDeduplicator();
        Assert.True(dedup.TryRegister("k1"));
        Assert.False(dedup.TryRegister("k1"));
    }
}