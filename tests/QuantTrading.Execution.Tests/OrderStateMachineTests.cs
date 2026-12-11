namespace QuantTrading.Execution.Tests;

using QuantTrading.Domain;
using QuantTrading.Execution;

public sealed class OrderStateMachineTests
{
    private static readonly UtcNanoseconds Now = new(100);

    [Fact]
    public void REQ002_STM_STM001_Local_validation_failed_becomes_Denied()
    {
        var order = CreateOrder(OrderStatus.Initialized, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.LocalValidationFailed, Now);
        Assert.Equal(OrderStatus.Denied, result.Order.Status);
        Assert.Equal(0, result.Order.FilledQuantity.Value);
        Assert.Equal(0, result.Order.LeavesQuantity.Value);
        Assert.Equal(5, result.Order.ClosedQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM002_Submit_moves_to_PendingSubmit()
    {
        var order = CreateOrder(OrderStatus.Initialized, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.SubmittedToBroker, Now);
        Assert.Equal(OrderStatus.PendingSubmit, result.Order.Status);
        Assert.Equal(5, result.Order.LeavesQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM003_Broker_accept_from_PendingSubmit()
    {
        var order = CreateOrder(OrderStatus.PendingSubmit, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.BrokerAccepted, Now);
        Assert.Equal(OrderStatus.Accepted, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM005_Partial_fill_from_PendingSubmit()
    {
        var order = CreateOrder(OrderStatus.PendingSubmit, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 2);
        Assert.Equal(OrderStatus.PartiallyFilled, result.Order.Status);
        Assert.Equal(2, result.Order.FilledQuantity.Value);
        Assert.Equal(3, result.Order.LeavesQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM014_Cancel_success()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 0, 3, 2);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelSucceeded, Now);
        Assert.Equal(OrderStatus.Canceled, result.Order.Status);
        Assert.Equal(0, result.Order.LeavesQuantity.Value);
        Assert.Equal(5, result.Order.ClosedQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STMX01_Denied_rejects_fill()
    {
        var order = CreateOrder(OrderStatus.Denied, 5, 0, 0, 5);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 1);
        Assert.True(result.InvalidTransition);
    }

    private static Order CreateOrder(
        OrderStatus status,
        decimal original,
        decimal filled,
        decimal leaves,
        decimal closed)
    {
        return new Order
        {
            OrderId = new OrderId("o1"),
            ClientOrderId = new ClientOrderId("c1"),
            InstrumentId = new InstrumentId("TX-202612"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(original),
            FilledQuantity = new Quantity(filled),
            LeavesQuantity = new Quantity(leaves),
            ClosedQuantity = new Quantity(closed),
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = status,
            StrategyId = new StrategyId("s1"),
            AccountId = new AccountId("acc1"),
            CreatedTimestamp = Now,
            UpdatedTimestamp = Now,
        };
    }
}