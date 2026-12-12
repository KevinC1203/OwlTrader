namespace QuantTrading.Execution.Tests;

using QuantTrading.Domain;
using QuantTrading.Execution;

/// <summary>
/// REQ-008 §3 core matrix coverage via <see cref="OrderStateMachine"/>.
/// </summary>
public sealed class OrderStateMachineMatrixTests
{
    private static readonly UtcNanoseconds Now = new(100);

    [Fact]
    public void REQ002_STM_STM004_Broker_rejected_from_PendingSubmit()
    {
        var order = CreateOrder(OrderStatus.PendingSubmit, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.BrokerRejected, Now);
        Assert.Equal(OrderStatus.Rejected, result.Order.Status);
        Assert.Equal(5, result.Order.ClosedQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM006_Full_fill_from_PendingSubmit()
    {
        var order = CreateOrder(OrderStatus.PendingSubmit, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 5);
        Assert.Equal(OrderStatus.Filled, result.Order.Status);
        Assert.Equal(0, result.Order.LeavesQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM007_Partial_fill_from_Accepted()
    {
        var order = CreateOrder(OrderStatus.Accepted, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 2);
        Assert.Equal(OrderStatus.PartiallyFilled, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM008_Full_fill_from_Accepted()
    {
        var order = CreateOrder(OrderStatus.Accepted, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 5);
        Assert.Equal(OrderStatus.Filled, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM009_Additional_partial_on_PartiallyFilled()
    {
        var order = CreateOrder(OrderStatus.PartiallyFilled, 5, 2, 3, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 1);
        Assert.Equal(OrderStatus.PartiallyFilled, result.Order.Status);
        Assert.Equal(3, result.Order.FilledQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM010_Full_fill_from_PartiallyFilled()
    {
        var order = CreateOrder(OrderStatus.PartiallyFilled, 5, 2, 3, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 3);
        Assert.Equal(OrderStatus.Filled, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM011_Cancel_request_from_Accepted()
    {
        var order = CreateOrder(OrderStatus.Accepted, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelRequested, Now);
        Assert.Equal(OrderStatus.PendingCancel, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM012_Cancel_request_from_PartiallyFilled()
    {
        var order = CreateOrder(OrderStatus.PartiallyFilled, 5, 1, 4, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelRequested, Now);
        Assert.Equal(OrderStatus.PendingCancel, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM013_Fill_during_PendingCancel_status_unchanged()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 1, 4, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 1);
        Assert.Equal(OrderStatus.PendingCancel, result.Order.Status);
        Assert.Equal(1, result.Order.FilledQuantity.Value);
    }

    [Fact]
    public void REQ002_STM_STM015_Cancel_failed_with_no_fills_returns_Accepted()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelFailed, Now);
        Assert.Equal(OrderStatus.Accepted, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM016_Cancel_failed_with_partial_fill_returns_PartiallyFilled()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 2, 3, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelFailed, Now);
        Assert.Equal(OrderStatus.PartiallyFilled, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM017_Cancel_failed_when_fully_filled_returns_Filled()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 5, 0, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelFailed, Now);
        Assert.Equal(OrderStatus.Filled, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM019_PendingCancel_timeout_to_Unknown()
    {
        var order = CreateOrder(OrderStatus.PendingCancel, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.DisconnectedOrTimeout, Now);
        Assert.Equal(OrderStatus.Unknown, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM020_Accepted_disconnect_to_Unknown()
    {
        var order = CreateOrder(OrderStatus.Accepted, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.DisconnectedOrTimeout, Now);
        Assert.Equal(OrderStatus.Unknown, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM021_PartiallyFilled_disconnect_to_Unknown()
    {
        var order = CreateOrder(OrderStatus.PartiallyFilled, 5, 2, 3, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.DisconnectedOrTimeout, Now);
        Assert.Equal(OrderStatus.Unknown, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STM023_Remainder_canceled_from_Accepted()
    {
        var order = CreateOrder(OrderStatus.Accepted, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.RemainderCanceled, Now);
        Assert.Equal(OrderStatus.Canceled, result.Order.Status);
        Assert.Equal(0, result.Order.LeavesQuantity.Value);
    }

    [Theory]
    [InlineData(OrderReconciliationTarget.WorkingAccepted, OrderStatus.Accepted)]
    [InlineData(OrderReconciliationTarget.WorkingPartiallyFilled, OrderStatus.PartiallyFilled)]
    [InlineData(OrderReconciliationTarget.Filled, OrderStatus.Filled)]
    [InlineData(OrderReconciliationTarget.Canceled, OrderStatus.Canceled)]
    [InlineData(OrderReconciliationTarget.Rejected, OrderStatus.Rejected)]
    public void REQ002_STM_STM022_Reconciliation_from_Unknown(
        OrderReconciliationTarget target,
        OrderStatus expected)
    {
        var order = CreateOrder(OrderStatus.Unknown, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(
            order,
            OrderStimulus.ReconciliationOutcomeApplied,
            Now,
            reconciliationTarget: target);
        Assert.Equal(expected, result.Order.Status);
    }

    [Fact]
    public void REQ002_STM_STMX02_Rejected_rejects_fill()
    {
        var order = CreateOrder(OrderStatus.Rejected, 5, 0, 0, 5);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 1);
        Assert.True(result.InvalidTransition);
    }

    [Fact]
    public void REQ002_STM_STMX03_Filled_rejects_cancel_request()
    {
        var order = CreateOrder(OrderStatus.Filled, 5, 5, 0, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelRequested, Now);
        Assert.True(result.InvalidTransition);
    }

    [Fact]
    public void REQ002_STM_STMX04_Canceled_rejects_cancel_request()
    {
        var order = CreateOrder(OrderStatus.Canceled, 5, 0, 0, 5);
        var result = OrderStateMachine.Apply(order, OrderStimulus.CancelRequested, Now);
        Assert.True(result.InvalidTransition);
    }

    [Fact]
    public void REQ002_STM_STMX05_Initialized_rejects_fill()
    {
        var order = CreateOrder(OrderStatus.Initialized, 5, 0, 5, 0);
        var result = OrderStateMachine.Apply(order, OrderStimulus.FillQuantityApplied, Now, fillQuantityDelta: 1);
        Assert.True(result.InvalidTransition);
    }

    private static Order CreateOrder(
        OrderStatus status,
        decimal original,
        decimal filled,
        decimal leaves,
        decimal closed) =>
        new()
        {
            OrderId = new OrderId("o-matrix"),
            ClientOrderId = new ClientOrderId("c-matrix"),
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