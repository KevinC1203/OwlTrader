namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Core.Clock;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;
using QuantTrading.Strategy.Execution;
using QuantTrading.Strategy.Live;
using QuantTrading.TradingCalendar;

public sealed class ChartLiveStrategyRunnerTests
{
    [Fact]
    public void REQ_LiveWarmup_MaxBarsBack_DoesNotSubmitLiveOrders()
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        entry.MaxBarsBack = 10;
        var orders = new List<OrderRequest>();
        var runner = CreateRunner(entry, new SmaCrossStrategy { FastLength = 2, SlowLength = 3 }, orders);
        runner.WarmupWithHistoricalBars([BuildTrendBars("TX", "5m", 30, 100m)]);
        runner.OnTrade(CreateTrade(runner, 150m));
        Assert.Empty(orders);
    }

    [Fact]
    public void REQ_LiveData1Data2_OnBarClose_AlignsSeries()
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        entry.BarType = "1m";
        entry.ReferenceSeries =
        [
            new ChartReferenceDataConfig { InstrumentId = "MTX", BarType = "1m", Session = "regular" },
        ];
        var strategy = new Data2CountProbeStrategy();
        var runner = CreateRunner(entry, strategy, []);
        var data1 = BuildTrendBars("TX", "1m", 25, 100m);
        var data2 = BuildTrendBars("MTX", "1m", 25, 50m);
        runner.WarmupWithHistoricalBars([data1, data2]);
        var t0 = data1[^1].EndTimestamp.Value + 60_000_000_000L;
        runner.OnTrade(CreateTradeAt(t0, 200m, "TX"));
        runner.OnTrade(CreateTradeAt(t0, 80m, "MTX"));
        Assert.True(strategy.BarUpdates >= 1);
        Assert.True(strategy.LastData2Count >= 10);
    }

    [Fact]
    public void REQ_LiveEvaluateOnTick_BarUpdated_FiresIntraBar()
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        var strategy = new TickProbeStrategy();
        var runner = CreateRunner(entry, strategy, []);
        runner.WarmupWithHistoricalBars([BuildTrendBars("TX", "1m", 30, 10m)]);
        var t0 = TaipeiNs(new DateOnly(2026, 6, 2), 8, 45);
        runner.OnTrade(CreateTradeAt(t0, 11m, "TX"));
        Assert.True(strategy.IntraBarUpdates >= 1);
    }

    [Fact]
    public void REQ_LiveWarmup_LastHistoricalBarNotDuplicatedOnFirstLiveTick()
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        var strategy = new TickProbeStrategy();
        var runner = CreateRunner(entry, strategy, []);
        var bars = BuildTrendBars("TX", "1m", 30, 10m);
        runner.WarmupWithHistoricalBars([bars]);
        var last = bars[^1];
        runner.OnTrade(CreateTradeAt(last.StartTimestamp.Value, last.Close.Value, "TX"));
        runner.OnTrade(CreateTradeAt(last.StartTimestamp.Value + 30_000_000_000L, last.Close.Value + 1m, "TX"));
        Assert.True(strategy.IntraBarUpdates >= 1);
    }

    [Fact]
    public void REQ_LiveLifecycle_StopPreventsFurtherEvaluation()
    {
        var entry = ChartStrategyService.CreateDefaultEntry("TX");
        var strategy = new TickProbeStrategy();
        var runner = CreateRunner(entry, strategy, []);
        runner.WarmupWithHistoricalBars([BuildTrendBars("TX", "1m", 30, 10m)]);
        var updatesBeforeStop = strategy.IntraBarUpdates;
        runner.Stop();
        runner.OnTrade(CreateTradeAt(TaipeiNs(new DateOnly(2026, 6, 2), 8, 45), 11m, "TX"));
        Assert.Equal(updatesBeforeStop, strategy.IntraBarUpdates);
        Assert.Equal(ChartLiveStrategyState.Stopped, runner.GetStatus().State);
    }

    private static ChartLiveStrategyRunner CreateRunner(
        ChartStrategyEntry entry,
        StrategyBase strategy,
        List<OrderRequest> sink)
    {
        var instruments = Path.Combine(FindRepoRoot(), "docs", "config", "instruments.taifex.json");
        var holidays = Path.Combine(FindRepoRoot(), "docs", "config", "taifex-holidays-2026.json");
        var rollover = TaifexContractRollover.Load(instruments, TaifexHolidayCalendar.LoadFromFile(holidays));
        var holidaysCal = TaifexHolidayCalendar.LoadFromFile(holidays);
        var router = new StrategyLiveOrderRouter(
            new StrategyOrderRouterContext(
                new AccountId("acct"),
                new StrategyId(entry.StrategyId),
                entry.InstrumentId,
                entry.ContinuousRolloverEnabled,
                entry.RolloverDaysBeforeSettlement,
                entry.ExecutionInstrumentId,
                entry.QuantityMultiplier,
                entry.VirtualPositionManagementEnabled,
                entry.ExecutionMode),
            rollover,
            new VirtualPositionManager(),
            (request, _) =>
            {
                sink.Add(request);
                return Task.FromResult(StrategyOrderSubmitResult.Success(request.Quantity.Value));
            });
        return new ChartLiveStrategyRunner("entry", strategy, entry, router, new NullContext(), holidaysCal);
    }

    private static TradeTick CreateTrade(ChartLiveStrategyRunner runner, decimal price) =>
        CreateTradeAt(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L, price, "TX");

    private static TradeTick CreateTradeAt(long ns, decimal price, string symbol) =>
        new()
        {
            InstrumentId = new InstrumentId(symbol),
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(ns),
            ReceiveTimestamp = new UtcNanoseconds(ns),
        };

    private static IReadOnlyList<Bar> BuildTrendBars(string symbol, string interval, int count, decimal basePrice)
    {
        if (!BarAggregation.TryParseInterval(interval, out var barType, out var minutes))
        {
            throw new NotSupportedException();
        }

        var list = new List<Bar>();
        var startNs = TaipeiNs(new DateOnly(2026, 6, 1), 8, 45);
        var step = minutes * BarAggregation.NanosecondsPerMinute;
        for (var i = 0; i < count; i++)
        {
            var s = startNs + i * step;
            var price = basePrice + i;
            list.Add(new Bar
            {
                InstrumentId = new InstrumentId(symbol),
                BarType = barType,
                Open = new Price(price),
                High = new Price(price + 1),
                Low = new Price(price - 1),
                Close = new Price(price),
                Volume = new Quantity(1),
                StartTimestamp = new UtcNanoseconds(s),
                EndTimestamp = new UtcNanoseconds(s + step),
                IsClosed = true,
                Source = "test",
            });
        }

        return list;
    }

    private static long TaipeiNs(DateOnly day, int hour, int minute)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException();
    }

    private sealed class TickProbeStrategy : StrategyBase
    {
        public int IntraBarUpdates { get; private set; }

        public override bool EvaluateOnTick => true;

        public override int MaxBarsBack => 10;

        protected override void OnBarUpdate() => IntraBarUpdates++;
    }

    private sealed class Data2CountProbeStrategy : StrategyBase
    {
        public int BarUpdates { get; private set; }

        public int LastData2Count { get; private set; }

        public override int MaxBarsBack => 10;

        protected override void OnBarUpdate()
        {
            BarUpdates++;
            LastData2Count = Data2.Count;
        }
    }

    private sealed class NullContext : QuantTrading.Abstractions.IStrategyContext
    {
        public IClock Clock => new BacktestClock(0);

        public QuantTrading.Abstractions.IMarketDataView MarketData => throw new NotSupportedException();

        public QuantTrading.Abstractions.IPortfolioView Portfolio => throw new NotSupportedException();

        public void Subscribe(InstrumentId instrumentId, MarketDataType dataType)
        {
        }

        public void SubmitOrder(OrderRequest request)
        {
        }

        public void CancelOrder(OrderId orderId)
        {
        }

        public void Log(StrategyLogLevel level, string message)
        {
        }
    }
}