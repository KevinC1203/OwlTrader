namespace QuantTrading.Strategy.Tests;

using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.Strategy.Live;
using QuantTrading.TradingCalendar;

public sealed class LiveStrategyExecutionTests
{
    [Fact]
    public async Task REQ_VirtualPositionManager_LiveRouter_AA_Isolation()
    {
        var instruments = Path.Combine(RepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(RepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var virtuals = new VirtualPositionManager { Mode = StrategyExecutionMode.AA };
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
            virtuals,
            (request, _) =>
            {
                submitted.Add(request);
                return Task.FromResult(StrategyOrderSubmitResult.Success(request.Quantity.Value));
            });

        var longStrategy = new IntentOnDemandStrategy();
        longStrategy.RestoreSignalPosition(0, 0);
        virtuals.Set("a", new VirtualPositionState(0, 0));
        await router.RouteIntentsAsync(
            "a",
            longStrategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.Buy, 2, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);

        var shortStrategy = new IntentOnDemandStrategy();
        shortStrategy.RestoreSignalPosition(0, 0);
        virtuals.Set("b", new VirtualPositionState(0, 0));
        await router.RouteIntentsAsync(
            "b",
            shortStrategy,
            [new StrategyOrderIntent(StrategyOrderActionKind.SellShort, 1, null, new UtcNanoseconds(0))],
            100m,
            new DateOnly(2026, 6, 2),
            CancellationToken.None);

        Assert.Equal(2, submitted.Count);
        Assert.Equal(2, virtuals.Get("a").NetQuantity);
        Assert.Equal(-1, virtuals.Get("b").NetQuantity);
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

    private sealed class IntentOnDemandStrategy : StrategyBase
    {
        protected override void OnBarUpdate()
        {
        }
    }
}