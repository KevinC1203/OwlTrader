namespace QuantTrading.Execution.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.BrokerRouting;
using QuantTrading.Execution;
using QuantTrading.Risk;

public sealed class ExecutionEngineModifyTests
{
    private static readonly InstrumentId Tx = new("TX-202612");
    private static readonly AccountId Acc = new("acc1");

    [Fact]
    public void REQ013_AC01_Modify_price_amend_dispatches_to_adapter()
    {
        var cache = new TradingCache();
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        var routing = new InMemoryRoutingBook();
        var engine = CreateEngine(cache, risk, client, routing);
        var orderId = SeedWorkingOrder(engine, cache);

        engine.ModifyOrder(new ModifyOrderCommand
        {
            OrderId = orderId,
            Modification = new OrderModification { NewLimitPrice = new Price(101) },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        Assert.Equal(OrderStatus.PendingUpdate, cache.GetOrder(orderId)!.Status);
        Assert.Single(client.ModifyCalls);
    }

    [Fact]
    public void REQ013_AC02_Qty_reduction_validates_and_dispatches()
    {
        var cache = new TradingCache();
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        var routing = new InMemoryRoutingBook();
        var engine = CreateEngine(cache, risk, client, routing);
        var orderId = SeedWorkingOrder(engine, cache);

        engine.ModifyOrder(new ModifyOrderCommand
        {
            OrderId = orderId,
            Modification = new OrderModification { NewQuantity = new Quantity(3) },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        Assert.Equal(OrderStatus.PendingUpdate, cache.GetOrder(orderId)!.Status);
        Assert.Equal(3, client.ModifyCalls.Single().modification.NewQuantity!.Value.Value);
    }

    [Fact]
    public void REQ013_AC03_Modify_rejected_from_filled_state()
    {
        var cache = new TradingCache();
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(2));
        var engine = CreateEngine(cache, risk, client, new InMemoryRoutingBook());
        var orderId = SeedWorkingOrder(engine, cache);
        engine.TryApplyFill(CreateFill(orderId, 5), "f1");

        engine.ModifyOrder(new ModifyOrderCommand
        {
            OrderId = orderId,
            Modification = new OrderModification { NewLimitPrice = new Price(99) },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 2,
        });

        Assert.Empty(client.ModifyCalls);
        Assert.Equal(OrderStatus.Filled, cache.GetOrder(orderId)!.Status);
    }

    [Fact]
    public void REQ013_AC04_Modify_risk_failure_does_not_dispatch()
    {
        var cache = new TradingCache();
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        var engine = CreateEngine(cache, risk, client, new InMemoryRoutingBook());
        var orderId = SeedWorkingOrder(engine, cache);
        risk.DisableTrading("halt");

        engine.ModifyOrder(new ModifyOrderCommand
        {
            OrderId = orderId,
            Modification = new OrderModification { NewLimitPrice = new Price(101) },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        Assert.Empty(client.ModifyCalls);
        Assert.Equal(OrderStatus.Accepted, cache.GetOrder(orderId)!.Status);
    }

    [Fact]
    public void REQ013_AC06_Stock_order_routes_when_account_allows_stock()
    {
        var cache = new TradingCache();
        var catalog = StockOptionCatalog([AssetClass.Stock]);
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5000, MaxOrderQuantity = 5000 }, static () => new UtcNanoseconds(1));
        var engine = new ExecutionEngine(
            cache,
            risk,
            static () => new UtcNanoseconds(1),
            executionClient: client,
            accountCatalog: catalog,
            requireAccountIdOnOrders: true);

        engine.SubmitOrder(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("2330"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1000),
                LimitPrice = new Price(500),
                StrategyId = new StrategyId("s1"),
                AccountId = Acc,
                ClientOrderId = new ClientOrderId("stk0002"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        var order = cache.GetAllOrders().Single();
        Assert.Equal(OrderStatus.PendingSubmit, order.Status);
        Assert.Single(client.Submits);
        Assert.Equal("2330", client.Submits[0].InstrumentId.Value);
    }

    [Fact]
    public void REQ013_AC07_Option_order_routes_when_account_allows_option()
    {
        var cache = new TradingCache();
        var catalog = StockOptionCatalog([AssetClass.Future, AssetClass.Option]);
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 100, MaxOrderQuantity = 100 }, static () => new UtcNanoseconds(1));
        var engine = new ExecutionEngine(
            cache,
            risk,
            static () => new UtcNanoseconds(1),
            executionClient: client,
            accountCatalog: catalog,
            requireAccountIdOnOrders: true);

        engine.SubmitOrder(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TXO-202612-18000-C"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1),
                LimitPrice = new Price(50),
                StrategyId = new StrategyId("s1"),
                AccountId = Acc,
                ClientOrderId = new ClientOrderId("opt0001"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        var order = cache.GetAllOrders().Single();
        Assert.Equal(OrderStatus.PendingSubmit, order.Status);
        Assert.Single(client.Submits);
        Assert.StartsWith("TXO", client.Submits[0].InstrumentId.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ013_AC05_Stock_routing_rejects_mismatched_account()
    {
        var cache = new TradingCache();
        var catalog = new AccountBindingCatalog(
        [
            new TradingAccountBinding
            {
                AccountId = Acc,
                DisplayName = "Fut only",
                ExecutionClientId = new BrokerClientId("fubon"),
                DataClientId = new BrokerClientId("fubon"),
                AllowedAssetClasses = [AssetClass.Future],
            },
        ],
        []);
        var client = new RecordingExecutionClient();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        var engine = new ExecutionEngine(
            cache,
            risk,
            static () => new UtcNanoseconds(1),
            executionClient: client,
            accountCatalog: catalog,
            requireAccountIdOnOrders: true);

        engine.SubmitOrder(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = new InstrumentId("2330"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1000),
                LimitPrice = new Price(500),
                StrategyId = new StrategyId("s1"),
                AccountId = Acc,
                ClientOrderId = new ClientOrderId("stk0001"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });

        var order = cache.GetAllOrders().Single();
        Assert.Equal(OrderStatus.Denied, order.Status);
        Assert.Empty(client.Submits);
    }

    private static ExecutionEngine CreateEngine(
        TradingCache cache,
        RiskEngine risk,
        RecordingExecutionClient client,
        IOrderExecutionRoutingBook routing) =>
        new(
            cache,
            risk,
            static () => new UtcNanoseconds(1),
            executionClient: client,
            routingBook: routing);

    private static OrderId SeedWorkingOrder(ExecutionEngine engine, TradingCache cache, decimal quantity = 5)
    {
        engine.SubmitOrder(new SubmitOrderCommand
        {
            Request = new OrderRequest
            {
                InstrumentId = Tx,
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(quantity),
                LimitPrice = new Price(100),
                StrategyId = new StrategyId("s1"),
                AccountId = Acc,
                ClientOrderId = new ClientOrderId("lim001"),
            },
            CorrelationId = Guid.NewGuid(),
            CommandTimestampNs = 1,
        });
        var orderId = cache.GetAllOrders().Single().OrderId;
        engine.ApplyBrokerAccepted(orderId);
        return orderId;
    }

    private static Fill CreateFill(OrderId orderId, decimal qty) =>
        new()
        {
            FillId = new FillId("f1"),
            OrderId = orderId,
            InstrumentId = Tx,
            Price = new Price(100),
            Quantity = new Quantity(qty),
            Side = OrderSide.Buy,
            Commission = Money.Zero,
            Currency = "TWD",
            EventTimestamp = new UtcNanoseconds(2),
            ReceiveTimestamp = new UtcNanoseconds(2),
        };

    private sealed class RecordingExecutionClient : IExecutionClient
    {
        public List<Order> Submits { get; } = [];
        public List<(OrderId id, OrderModification modification)> ModifyCalls { get; } = [];

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SubmitOrderAsync(Order order, CancellationToken cancellationToken)
        {
            Submits.Add(order);
            return Task.CompletedTask;
        }

        public Task CancelOrderAsync(OrderId orderId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task ModifyOrderAsync(OrderId orderId, OrderModification modification, CancellationToken cancellationToken)
        {
            ModifyCalls.Add((orderId, modification));
            return Task.CompletedTask;
        }

        public Task QueryOpenOrdersAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task QueryPositionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task QueryAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static AccountBindingCatalog StockOptionCatalog(IReadOnlyList<AssetClass> allowed) =>
        new(
        [
            new TradingAccountBinding
            {
                AccountId = Acc,
                DisplayName = "Multi",
                ExecutionClientId = new BrokerClientId("fubon"),
                DataClientId = new BrokerClientId("fubon"),
                AllowedAssetClasses = allowed,
            },
        ],
        []);

    private sealed class InMemoryRoutingBook : IOrderExecutionRoutingBook
    {
        private readonly Dictionary<OrderId, BrokerClientId> _map = new();

        public void Remember(OrderId orderId, BrokerClientId clientId) => _map[orderId] = clientId;

        public bool TryGet(OrderId orderId, out BrokerClientId clientId)
        {
            if (_map.TryGetValue(orderId, out var id))
            {
                clientId = id;
                return true;
            }

            clientId = new BrokerClientId("default");
            _map[orderId] = clientId;
            return true;
        }
    }
}