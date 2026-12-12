namespace QuantTrading.Risk.Tests;

using QuantTrading.Cache;
using QuantTrading.Domain;
using QuantTrading.Risk;

public sealed class RiskEngineTests
{
    private static readonly AccountId Account = new("acc1");
    private static readonly InstrumentId Instrument = new("TX-202612");

    [Fact]
    public void REQ004_AC01_Buy_blocked_when_buy_exposure_exceeds_limit()
    {
        var cache = new TradingCache();
        SeedPosition(cache, 3);
        SeedOpenBuy(cache, leaves: 2);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));

        var result = risk.ValidateOrder(CreateBuyOrder(1));
        Assert.False(result.IsAccepted);
    }

    [Fact]
    public void REQ004_AC02_Buy_allowed_at_limit_boundary()
    {
        var cache = new TradingCache();
        SeedPosition(cache, 3);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));

        var result = risk.ValidateOrder(CreateBuyOrder(2));
        Assert.True(result.IsAccepted);
    }

    [Fact]
    public void REQ004_AC05_Kill_switch_denies_new_orders()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));
        risk.DisableTrading("halt");

        var result = risk.ValidateOrder(CreateBuyOrder(1));
        Assert.False(result.IsAccepted);
    }

  [Fact]
    public void REQ004_AC06_Kill_switch_allows_cancel_validation()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));
        risk.DisableTrading("halt");

        var result = risk.ValidateCancelOrder(new OrderId("o1"));
        Assert.True(result.IsAccepted);
    }

    private static OrderRequest CreateBuyOrder(decimal qty) =>
        new()
        {
            InstrumentId = Instrument,
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(qty),
            LimitPrice = new Price(100),
            StrategyId = new StrategyId("s1"),
            AccountId = Account,
            ClientOrderId = new ClientOrderId("abc"),
        };

    private static void SeedPosition(TradingCache cache, decimal quantity)
    {
        cache.UpsertPosition(new Position
        {
            PositionId = new PositionId("p1"),
            AccountId = Account,
            InstrumentId = Instrument,
            Side = PositionSide.Long,
            Quantity = new Quantity(quantity),
            AverageEntryPrice = new Price(100),
            RealizedPnL = Money.Zero,
            UnrealizedPnL = Money.Zero,
            Fees = Money.Zero,
            LastUpdatedTimestamp = new UtcNanoseconds(1),
        });
    }

    private static void SeedOpenBuy(TradingCache cache, decimal leaves)
    {
        cache.UpsertOrder(new Order
        {
            OrderId = new OrderId("open-buy"),
            ClientOrderId = new ClientOrderId("openbuy1"),
            InstrumentId = Instrument,
            Side = OrderSide.Buy,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(leaves),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(leaves),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = OrderStatus.Accepted,
            StrategyId = new StrategyId("s1"),
            AccountId = Account,
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        });
    }
}