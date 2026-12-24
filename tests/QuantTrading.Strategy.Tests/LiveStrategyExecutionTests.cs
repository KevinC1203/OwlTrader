namespace QuantTrading.Strategy.Tests;

using QuantTrading.Domain;
using QuantTrading.Strategy.BuiltIn;
using QuantTrading.Strategy.Execution;
using QuantTrading.Strategy.Live;
using QuantTrading.TradingCalendar;

public sealed class LiveStrategyExecutionTests
{
    [Fact]
    public async Task REQ_LiveOrderRouter_ContinuousContract_AndOrderSymbolMapper()
    {
        var instruments = Path.Combine(RepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(RepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var submitted = new List<OrderRequest>();
        var router = new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                new AccountId("acct"),
                new StrategyId("sma-cross"),
                "TX",
                ContinuousRolloverEnabled: true,
                RolloverDaysBeforeSettlement: 2,
                ExecutionInstrumentId: "MXF",
                QuantityMultiplier: 2m,
                VirtualPositionManagementEnabled: true,
                ExecutionMode: "aa"),
            rollover,
            (request, _) =>
            {
                submitted.Add(request);
                return Task.CompletedTask;
            });
        var strategy = new LongIntentStrategy();
        strategy.ConfigureBarSeries([BuildFlatBars(30, 100m)]);
        strategy.RunBarClose(29);
        await router.RouteIntentsAsync(
            "strategy-a",
            strategy,
            strategy.DrainOrderIntents(),
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);
        Assert.Single(submitted);
        Assert.StartsWith("MTX", submitted[0].InstrumentId.Value, StringComparison.Ordinal);
        Assert.Equal(2m, submitted[0].Quantity.Value);
    }

    [Fact]
    public async Task REQ_VirtualPositionManager_LiveRouter_AA_Isolation()
    {
        var instruments = Path.Combine(RepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(RepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var submitted = new List<OrderRequest>();
        var router = new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                new AccountId("acct"),
                new StrategyId("sma-cross"),
                "TX",
                true,
                2,
                "TX",
                1m,
                true,
                "aa"),
            rollover,
            (request, _) =>
            {
                submitted.Add(request);
                return Task.CompletedTask;
            });

        var longStrategy = new LongIntentStrategy(quantity: 2);
        longStrategy.ConfigureBarSeries([BuildFlatBars(30, 100m)]);
        longStrategy.RunBarClose(29);
        await router.RouteIntentsAsync("a", longStrategy, longStrategy.DrainOrderIntents(), 100m, new DateOnly(2026, 6, 2), CancellationToken.None);

        var shortStrategy = new ShortIntentStrategy();
        shortStrategy.ConfigureBarSeries([BuildFlatBars(30, 100m)]);
        shortStrategy.RunBarClose(29);
        await router.RouteIntentsAsync("b", shortStrategy, shortStrategy.DrainOrderIntents(), 100m, new DateOnly(2026, 6, 2), CancellationToken.None);

        Assert.Equal(2, submitted.Count);
        Assert.Equal(2, router.VirtualPositions.Get("a").NetQuantity);
        Assert.Equal(-1, router.VirtualPositions.Get("b").NetQuantity);
    }

    private static IReadOnlyList<Bar> BuildFlatBars(int count, decimal basePrice)
    {
        var list = new List<Bar>();
        var start = 1_700_000_000_000_000_000L;
        for (var i = 0; i < count; i++)
        {
            var s = start + i * 60_000_000_000L;
            var price = basePrice + i * 0.1m;
            list.Add(new Bar
            {
                InstrumentId = new InstrumentId("TX"),
                BarType = QuantTrading.DataEngine.BarAggregation.OneMinute,
                Open = new Price(price),
                High = new Price(price),
                Low = new Price(price),
                Close = new Price(price),
                Volume = new Quantity(1),
                StartTimestamp = new UtcNanoseconds(s),
                EndTimestamp = new UtcNanoseconds(s + 60_000_000_000L),
                IsClosed = true,
                Source = "test",
            });
        }

        return list;
    }

    private sealed class LongIntentStrategy(int quantity = 1) : StrategyBase
    {
        public override int MaxBarsBack => 5;

        protected override void OnBarUpdate() => Buy(quantity);
    }

    private sealed class ShortIntentStrategy : StrategyBase
    {
        public override int MaxBarsBack => 5;

        protected override void OnBarUpdate() => SellShort(1);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}