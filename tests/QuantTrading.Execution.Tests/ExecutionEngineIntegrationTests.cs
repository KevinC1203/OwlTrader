namespace QuantTrading.Execution.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.Portfolio;
using QuantTrading.Risk;

public sealed class ExecutionEngineIntegrationTests
{
    [Fact]
    public void REQ002_AC15_Market_ROD_denied_without_broker_call()
    {
        var cache = new TradingCache();
        var calls = 0;
        var client = new FakeExecutionClient(() => calls++);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        var engine = new ExecutionEngine(cache, risk, static () => new UtcNanoseconds(1), executionClient: client);

        engine.SubmitOrder(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX-202612"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Market,
                Quantity = new Quantity(5),
                TimeInForce = TimeInForce.Day,
                StrategyId = new StrategyId("s1"),
                AccountId = new AccountId("acc1"),
                ClientOrderId = new ClientOrderId("mktrod001"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        var order = cache.GetAllOrders().Single();
        Assert.Equal(OrderStatus.Denied, order.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void REQ002_AC02_Partial_fill_updates_portfolio()
    {
        var cache = new TradingCache();
        var portfolio = new PortfolioEngine(cache, 1);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(2));
        var engine = new ExecutionEngine(
            cache,
            risk,
            static () => new UtcNanoseconds(2),
            onFillAccepted: fill => portfolio.ApplyFill(new AccountId("acc1"), fill));

        engine.SubmitOrder(CreateSubmitCommand(5));
        var order = cache.GetAllOrders().Single();
        engine.ApplyBrokerAccepted(order.OrderId);
        engine.TryApplyFill(CreateFill(order.OrderId, 2, 100), "fill-1");

        order = cache.GetOrder(order.OrderId)!;
        Assert.Equal(OrderStatus.PartiallyFilled, order.Status);
        Assert.Equal(2, cache.GetPosition(new AccountId("acc1"), new InstrumentId("TX-202612"))!.Quantity.Value);
    }

    private static SubmitOrderCommand CreateSubmitCommand(decimal quantity) =>
        new()
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX-202612"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(quantity),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("s1"),
                AccountId = new AccountId("acc1"),
                ClientOrderId = new ClientOrderId("lim001"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        };

    private static Fill CreateFill(OrderId orderId, decimal qty, decimal price) =>
        new()
        {
            FillId = new FillId("f1"),
            OrderId = orderId,
            InstrumentId = new InstrumentId("TX-202612"),
            Price = new Price(price),
            Quantity = new Quantity(qty),
            Side = OrderSide.Buy,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(2),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };

    private sealed class FakeExecutionClient(Action onSubmit) : IExecutionClient
    {
        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
        {
            onSubmit();
            return Task.CompletedTask;
        }

        public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken) =>
            Task.FromException(new NotSupportedException());

        public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}