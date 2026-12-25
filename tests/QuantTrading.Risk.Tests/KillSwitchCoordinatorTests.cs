namespace QuantTrading.Risk.Tests;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class KillSwitchCoordinatorTests
{
    private static readonly AccountId Account = new("acct");

    [Fact]
    public void REQ_Wave2_AC03_KillSwitch_Trip_CancelsAndFlattens()
    {
        var cache = new TradingCache();
        cache.UpsertPosition(new Position
        {
            PositionId = new PositionId("p1"),
            AccountId = Account,
            InstrumentId = new InstrumentId("TXFA6"),
            Side = PositionSide.Long,
            Quantity = new Quantity(2),
            AverageEntryPrice = new Price(18000),
            RealizedPnL = Money.Zero,
            UnrealizedPnL = Money.Zero,
            Fees = Money.Zero,
            LastUpdatedTimestamp = new UtcNanoseconds(1),
        });
        var now = new UtcNanoseconds(1);
        cache.UpsertOrder(new Order
        {
            OrderId = new OrderId("o1"),
            AccountId = Account,
            InstrumentId = new InstrumentId("TXFA6"),
            Side = OrderSide.Buy,
            Status = OrderStatus.Accepted,
            OriginalQuantity = new Quantity(1),
            LeavesQuantity = new Quantity(1),
            FilledQuantity = Quantity.Zero,
            ClosedQuantity = Quantity.Zero,
            OrderType = OrderType.Limit,
            LimitPrice = new Price(17900),
            TimeInForce = TimeInForce.Day,
            ClientOrderId = new ClientOrderId("c1"),
            StrategyId = new StrategyId("test"),
            CreatedTimestamp = now,
            UpdatedTimestamp = now,
        });

        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10, KillSwitchAutoFlatten = true },
            static () => new UtcNanoseconds(1));
        var cancels = new List<OrderId>();
        var submits = new List<OrderRequest>();
        var coordinator = new KillSwitchCoordinator(
            risk,
            cache,
            cmd =>
            {
                submits.Add(cmd.Request);
                return true;
            },
            cmd =>
            {
                cancels.Add(cmd.OrderId);
                return true;
            },
            static () => new UtcNanoseconds(2),
            static () => new RiskLimits { KillSwitchAutoFlatten = true, MaxNetPosition = 10, MaxOrderQuantity = 10 });

        var result = coordinator.Trip("test trip");
        Assert.True(risk.KillSwitch.IsTripped);
        Assert.Equal(1, result.CanceledOpenOrders);
        Assert.Single(result.FlattenOrders);
        Assert.Single(cancels);
        Assert.Single(submits);
        Assert.Equal(OrderSide.Sell, submits[0].Side);
        Assert.Equal(TimeInForce.ImmediateOrCancel, submits[0].TimeInForce);

        coordinator.Reset();
        Assert.False(risk.KillSwitch.IsTripped);
        Assert.True(risk.TradingEnabled);
    }

    [Fact]
    public void REQ_Wave2_AC04_KillSwitch_BlocksNewEntries_AllowsFlattenTag()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 10, MaxOrderQuantity = 10 }, static () => new UtcNanoseconds(1));
        risk.TripKillSwitch("manual");
        var entry = new OrderRequest
        {
            InstrumentId = new InstrumentId("TX"),
            Side = OrderSide.Buy,
            OrderType = OrderType.Market,
            Quantity = new Quantity(1),
            TimeInForce = TimeInForce.ImmediateOrCancel,
            StrategyId = new StrategyId("test"),
            AccountId = Account,
            ClientOrderId = new ClientOrderId("c2"),
        };
        Assert.False(risk.ValidateOrder(entry).IsAccepted);

        cache.UpsertPosition(new Position
        {
            PositionId = new PositionId("p2"),
            AccountId = Account,
            InstrumentId = new InstrumentId("TX"),
            Side = PositionSide.Long,
            Quantity = new Quantity(1),
            AverageEntryPrice = new Price(100),
            RealizedPnL = Money.Zero,
            UnrealizedPnL = Money.Zero,
            Fees = Money.Zero,
            LastUpdatedTimestamp = new UtcNanoseconds(1),
        });
        var flatten = new OrderRequest
        {
            InstrumentId = entry.InstrumentId,
            Side = OrderSide.Sell,
            OrderType = entry.OrderType,
            Quantity = entry.Quantity,
            TimeInForce = entry.TimeInForce,
            StrategyId = entry.StrategyId,
            AccountId = Account,
            ClientOrderId = new ClientOrderId("c3"),
            Tags = new Dictionary<string, string> { [KillSwitchFlattenService.FlattenOrderTag] = "true" },
        };
        Assert.True(risk.ValidateOrder(flatten).IsAccepted);
    }
}