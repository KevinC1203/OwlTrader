namespace QuantTrading.Strategy.Tests;

using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.Strategy.Live;
using QuantTrading.TradingCalendar;

public sealed class StrategyLiveOrderRouterTests
{
    [Fact]
    public async Task REQ_LiveRouter_ShortMinusOne_BuyOne_SubmitsBuyTwoSignalUnits()
    {
        var submitted = new List<(OrderSide Side, decimal Qty)>();
        var router = CreateRouter(quantityMultiplier: 1m, submitted);
        var strategy = new LongIntentStrategy(quantity: 1);
        strategy.RestoreSignalPosition(-1, 100m);
        router.VirtualPositions.Set("e1", new VirtualPositionState(-1, 100m));

        await RouteBuyIntentAsync(router, "e1", strategy);
        Assert.Single(submitted);
        Assert.Equal(OrderSide.Buy, submitted[0].Side);
        Assert.Equal(2m, submitted[0].Qty);
        Assert.Equal(1, strategy.CurrentContracts);
        Assert.Equal(1, router.VirtualPositions.Get("e1").NetQuantity);
    }

    [Fact]
    public async Task REQ_LiveRouter_Reversal_WithQuantityMultiplier_MapsExecutionLotsOnly()
    {
        var submitted = new List<(OrderSide Side, decimal Qty)>();
        var router = CreateRouter(quantityMultiplier: 4m, submitted, executionSymbol: "MXF");
        var strategy = new LongIntentStrategy(quantity: 1);
        strategy.RestoreSignalPosition(-1, 100m);
        router.VirtualPositions.Set("e1", new VirtualPositionState(-1, 100m));

        await RouteBuyIntentAsync(router, "e1", strategy);
        Assert.Single(submitted);
        Assert.Equal(8m, submitted[0].Qty);
        Assert.Equal(1, strategy.CurrentContracts);
        Assert.Equal(1, router.VirtualPositions.Get("e1").NetQuantity);
    }

    [Fact]
    public async Task REQ_LiveRouter_RejectedOrder_DoesNotMoveVirtualPosition()
    {
        var router = CreateRouter(
            1m,
            [],
            submit: (_, _) => Task.FromResult(StrategyOrderSubmitResult.Failure("REJECTED", "denied")));
        var strategy = new LongIntentStrategy(1);
        strategy.RestoreSignalPosition(-1, 100m);
        router.VirtualPositions.Set("e1", new VirtualPositionState(-1, 100m));

        var errors = await router.RouteIntentsAsync(
            "e1",
            strategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.Buy, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);
        Assert.Single(errors);
        Assert.Equal(-1, router.VirtualPositions.Get("e1").NetQuantity);
        Assert.Equal(-1, strategy.CurrentContracts);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC08_LiveRouter_CustomContinuous_ResolvesActiveTxContract()
    {
        var submitted = new List<string>();
        var instruments = Path.Combine(RepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(RepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var router = new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                new AccountId("acct"),
                new StrategyId("test"),
                "TX_PRE1D",
                ContinuousRolloverEnabled: true,
                RolloverDaysBeforeSettlement: 2,
                ExecutionInstrumentId: null,
                QuantityMultiplier: 1m,
                VirtualPositionManagementEnabled: true,
                ExecutionMode: "aa"),
            rollover,
            new VirtualPositionManager { Mode = StrategyExecutionMode.AA },
            (request, _) =>
            {
                submitted.Add(request.InstrumentId.Value);
                return Task.FromResult(StrategyOrderSubmitResult.Success(request.Quantity.Value));
            },
            (_, _) => "TX-202701");

        var strategy = new LongIntentStrategy(1);
        await router.RouteIntentsAsync(
            "e1",
            strategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.Buy, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);

        Assert.Single(submitted);
        Assert.Equal("TX-202701", submitted[0]);
    }

    [Fact]
    public async Task REQ_LiveRouter_LongPlusOne_SellShortOne_SubmitsSellTwo()
    {
        var submitted = new List<(OrderSide Side, decimal Qty)>();
        var router = CreateRouter(1m, submitted);
        var strategy = new LongIntentStrategy(quantity: 1);
        strategy.RestoreSignalPosition(1, 100m);
        router.VirtualPositions.Set("e1", new VirtualPositionState(1, 100m));

        await router.RouteIntentsAsync(
            "e1",
            strategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.SellShort, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);
        Assert.Single(submitted);
        Assert.Equal(OrderSide.Sell, submitted[0].Side);
        Assert.Equal(2m, submitted[0].Qty);
        Assert.Equal(-1, strategy.CurrentContracts);
    }

    [Theory]
    [InlineData(StrategyOrderActionKind.ExitLong, 0, 0)]
    [InlineData(StrategyOrderActionKind.ExitShort, 0, 0)]
    public async Task REQ_LiveRouter_NoOpExits_SubmitNoOrders(
        StrategyOrderActionKind kind,
        int position,
        int _)
    {
        var submitted = new List<(OrderSide Side, decimal Qty)>();
        var router = CreateRouter(1m, submitted);
        var strategy = new LongIntentStrategy(1);
        strategy.RestoreSignalPosition(position, 100m);
        router.VirtualPositions.Set("e1", new VirtualPositionState(position, 100m));

        var errors = await router.RouteIntentsAsync(
            "e1",
            strategy,
            [new StrategyOrderIntent(kind, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);
        Assert.Empty(submitted);
        Assert.Empty(errors);
    }

    private static async Task RouteBuyIntentAsync(StrategyLiveOrderRouter router, string entryId, StrategyBase strategy)
    {
        await router.RouteIntentsAsync(
            entryId,
            strategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.Buy, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);
    }

    private static StrategyLiveOrderRouter CreateRouter(
        decimal quantityMultiplier,
        List<(OrderSide Side, decimal Qty)> sink,
        string executionSymbol = "TX",
        Func<OrderRequest, CancellationToken, Task<StrategyOrderSubmitResult>>? submit = null)
    {
        var instruments = Path.Combine(RepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(RepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        submit ??= (request, _) =>
        {
            sink.Add((request.Side, request.Quantity.Value));
            return Task.FromResult(StrategyOrderSubmitResult.Success(request.Quantity.Value));
        };
        return new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                new AccountId("acct"),
                new StrategyId("test"),
                "TX",
                ContinuousRolloverEnabled: false,
                RolloverDaysBeforeSettlement: 2,
                ExecutionInstrumentId: executionSymbol,
                QuantityMultiplier: quantityMultiplier,
                VirtualPositionManagementEnabled: true,
                ExecutionMode: "aa"),
            rollover,
            new VirtualPositionManager { Mode = StrategyExecutionMode.AA },
            submit);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException();
    }

    private sealed class LongIntentStrategy(int quantity) : StrategyBase
    {
        protected override void OnBarUpdate() => Buy(quantity);
    }
}