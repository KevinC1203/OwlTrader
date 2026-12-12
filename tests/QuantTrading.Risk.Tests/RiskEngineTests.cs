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
    public void REQ004_AC03_Unknown_buy_order_counts_toward_buy_exposure()
    {
        var cache = new TradingCache();
        SeedPosition(cache, 3);
        SeedOpenOrder(cache, OrderSide.Buy, leaves: 2, OrderStatus.Unknown);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));

        var result = risk.ValidateOrder(CreateBuyOrder(1));
        Assert.False(result.IsAccepted);
    }

    [Fact]
    public void REQ004_AC04_Sell_within_short_exposure_limit_passes()
    {
        var cache = new TradingCache();
        SeedPosition(cache, 5);
        var risk = new RiskEngine(cache, new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5 }, static () => new UtcNanoseconds(1));

        var result = risk.ValidateOrder(CreateSellOrder(1));
        Assert.True(result.IsAccepted);
    }

    [Fact]
    public void REQ004_AC07_Daily_loss_breached_rejects_non_reduce_only_sell()
    {
        var cache = new TradingCache();
        SeedPosition(cache, 2, realizedPnL: -6000, unrealizedPnL: 0);
        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5, MaxDailyLossTwd = 5000 },
            static () => new UtcNanoseconds(1));

        var result = risk.ValidateOrder(CreateSellOrder(3));
        Assert.False(result.IsAccepted);
        Assert.Equal("MAX_DAILY_LOSS", result.RejectionCode);
    }

    [Fact]
    public void REQ004_margin_utilization_denies_when_estimate_exceeds_equity_pct()
    {
        var cache = new TradingCache();
        var provider = new StubMarginProvider(new MarginRiskSnapshot(Equity: 100_000, EstimatedTotalMargin: 90_000));
        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5, MarginUtilizationMaxPct = 80 },
            static () => new UtcNanoseconds(1),
            marginProvider: provider);

        var result = risk.ValidateOrder(CreateBuyOrder(1));
        Assert.False(result.IsAccepted);
        Assert.Equal("MARGIN_UTILIZATION", result.RejectionCode);
    }

    [Fact]
    public void REQ004_order_rate_limits_submissions_per_second()
    {
        var cache = new TradingCache();
        var risk = new RiskEngine(
            cache,
            new RiskLimits { MaxNetPosition = 5, MaxOrderQuantity = 5, OrderRatePerSecond = 2 },
            static () => new UtcNanoseconds(1));

        Assert.True(risk.ValidateOrder(CreateBuyOrder(1)).IsAccepted);
        Assert.True(risk.ValidateOrder(CreateBuyOrder(1)).IsAccepted);
        Assert.False(risk.ValidateOrder(CreateBuyOrder(1)).IsAccepted);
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
        CreateOrder(OrderSide.Buy, qty);

    private static OrderRequest CreateSellOrder(decimal qty) =>
        CreateOrder(OrderSide.Sell, qty);

    private static OrderRequest CreateOrder(OrderSide side, decimal qty) =>
        new()
        {
            InstrumentId = Instrument,
            Side = side,
            OrderType = OrderType.Limit,
            Quantity = new Quantity(qty),
            LimitPrice = new Price(100),
            StrategyId = new StrategyId("s1"),
            AccountId = Account,
            ClientOrderId = new ClientOrderId(Guid.NewGuid().ToString("N")[..8]),
        };

    private static void SeedPosition(
        TradingCache cache,
        decimal quantity,
        decimal realizedPnL = 0,
        decimal unrealizedPnL = 0)
    {
        cache.UpsertPosition(new Position
        {
            PositionId = new PositionId("p1"),
            AccountId = Account,
            InstrumentId = Instrument,
            Side = PositionSide.Long,
            Quantity = new Quantity(quantity),
            AverageEntryPrice = new Price(100),
            RealizedPnL = new Money(realizedPnL),
            UnrealizedPnL = new Money(unrealizedPnL),
            Fees = Money.Zero,
            LastUpdatedTimestamp = new UtcNanoseconds(1),
        });
    }

    private static void SeedOpenBuy(TradingCache cache, decimal leaves) =>
        SeedOpenOrder(cache, OrderSide.Buy, leaves, OrderStatus.Accepted);

    private static void SeedOpenOrder(
        TradingCache cache,
        OrderSide side,
        decimal leaves,
        OrderStatus status)
    {
        cache.UpsertOrder(new Order
        {
            OrderId = new OrderId($"open-{Guid.NewGuid():N}"),
            ClientOrderId = new ClientOrderId(Guid.NewGuid().ToString("N")[..8]),
            InstrumentId = Instrument,
            Side = side,
            OrderType = OrderType.Limit,
            OriginalQuantity = new Quantity(leaves),
            FilledQuantity = Quantity.Zero,
            LeavesQuantity = new Quantity(leaves),
            ClosedQuantity = Quantity.Zero,
            LimitPrice = new Price(100),
            TimeInForce = TimeInForce.Day,
            Status = status,
            StrategyId = new StrategyId("s1"),
            AccountId = Account,
            CreatedTimestamp = new UtcNanoseconds(1),
            UpdatedTimestamp = new UtcNanoseconds(1),
        });
    }

    private sealed class StubMarginProvider(MarginRiskSnapshot snapshot) : IMarginRiskSnapshotProvider
    {
        public MarginRiskSnapshot? TryGetSnapshot(AccountId accountId) => snapshot;
    }
}