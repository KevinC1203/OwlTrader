namespace QuantTrading.Execution.Tests;

using QuantTrading.Domain;
using QuantTrading.Execution;

public sealed class OrderModificationValidatorTests
{
    private static Order SampleOrder(decimal original = 5m, decimal filled = 0m) =>
        new()
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(original),
            FilledQuantity = new Quantity(filled),
            LeavesQuantity = new Quantity(original - filled),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Accepted,
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        };

    [Fact]
    public void REQ013_modify_price_only_omitting_quantity_is_valid()
    {
        var order = SampleOrder();
        var modification = new OrderModification { NewLimitPrice = new Price(101) };

        Assert.True(OrderModificationValidator.TryValidate(order, modification, out _, out _));
    }

    [Fact]
    public void REQ013_modify_price_only_with_unchanged_quantity_normalized_and_valid()
    {
        var order = SampleOrder();
        var modification = new OrderModification
        {
            NewLimitPrice = new Price(101),
            NewQuantity = new Quantity(5),
        };

        var normalized = OrderModificationValidator.Normalize(order, modification);
        Assert.Null(normalized.NewQuantity);
        Assert.True(OrderModificationValidator.TryValidate(order, modification, out var code, out _));
        Assert.Equal(string.Empty, code);
    }

    [Fact]
    public void REQ013_modify_rejects_non_positive_price()
    {
        var order = SampleOrder();
        var modification = new OrderModification { NewLimitPrice = new Price(0) };

        Assert.False(OrderModificationValidator.TryValidate(order, modification, out var code, out var reason));
        Assert.Equal("MODIFY_PRICE", code);
        Assert.Contains("greater than zero", reason, StringComparison.OrdinalIgnoreCase);
    }
}