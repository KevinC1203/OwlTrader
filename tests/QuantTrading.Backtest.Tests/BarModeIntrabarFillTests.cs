namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;

public sealed class BarModeIntrabarFillTests
{
    [Fact]
    public void REQ_Intrabar_AC01_BuyStop_FillsAtTrigger()
    {
        var bar = MakeBar(0, open: 100m, high: 105m, low: 99m, close: 104m);
        var intent = new StrategyOrderIntent(
            StrategyOrderActionKind.Buy,
            1,
            null,
            bar.EndTimestamp,
            StrategyOrderExecutionStyle.Stop,
            102m,
            ActivatesNextBar: false);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(102.25m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC02_BuyStop_GapOpenFillsAtOpen()
    {
        var bar = MakeBar(0, open: 103m, high: 106m, low: 102m, close: 105m);
        var intent = new StrategyOrderIntent(
            StrategyOrderActionKind.Buy,
            1,
            null,
            bar.EndTimestamp,
            StrategyOrderExecutionStyle.Stop,
            102m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(103.25m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC03_NextBarStop_NotTriggered_Expires()
    {
        var bars = new[]
        {
            MakeBar(0, open: 100m, high: 101m, low: 99m, close: 100m),
            MakeBar(1, open: 100m, high: 101m, low: 99.5m, close: 100m),
        };
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new StubCatalog()));
        var strategy = new StopEntryProbeStrategy(stop: 105m);
        strategy.MaxBarsBack = 2;
        var request = Template(bars, strategy);
        var result = engine.RunWithLoadedSeries(request, [bars]);
        Assert.Empty(result.Fills);
    }

    [Fact]
    public void REQ_Intrabar_AC05_BuyLimit_FillsAtLimit_NoAdverseSlippage()
    {
        var bar = MakeBar(0, open: 100m, high: 101m, low: 98.5m, close: 100m);
        var intent = LimitIntent(StrategyOrderActionKind.Buy, 99m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(99m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC06_BuyLimit_GapOpen_FillsAtOpen()
    {
        var bar = MakeBar(0, open: 97m, high: 100m, low: 96.5m, close: 99m);
        var intent = LimitIntent(StrategyOrderActionKind.Buy, 99m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(97m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC07_SellLimit_FillsAtLimit_NoAdverseSlippage()
    {
        var bar = MakeBar(0, open: 100m, high: 101.5m, low: 99m, close: 100m);
        var intent = LimitIntent(StrategyOrderActionKind.ExitLong, 101m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(101m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC08_SellShortStop_AppliesSlippage()
    {
        var bar = MakeBar(0, open: 100m, high: 101m, low: 98m, close: 99m);
        var intent = StopIntent(StrategyOrderActionKind.SellShort, 99m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(98.75m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC09_SellShortLimit_FillsAtLimit()
    {
        var bar = MakeBar(0, open: 100m, high: 101m, low: 99m, close: 100m);
        var intent = LimitIntent(StrategyOrderActionKind.SellShort, 101m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(101m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC10_BuyToCoverStop_GapOpen_WithSlippage()
    {
        var bar = MakeBar(0, open: 103m, high: 104m, low: 102m, close: 103m);
        var intent = StopIntent(StrategyOrderActionKind.ExitShort, 102m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(103.25m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC11_BuyToCoverLimit_GapOpen_FillsAtOpen()
    {
        var bar = MakeBar(0, open: 97m, high: 99m, low: 96.5m, close: 98m);
        var intent = LimitIntent(StrategyOrderActionKind.ExitShort, 99m);
        Assert.True(BarModeIntrabarFillMatcher.TryFill(intent, bar, slippagePricePoints: 0.25m, out var price));
        Assert.Equal(97m, price);
    }

    [Fact]
    public void REQ_Intrabar_AC04_ManagedStopLoss_FillsAtExactStop()
    {
        var bars = new[]
        {
            MakeBar(0, open: 100m, high: 101m, low: 99m, close: 100m),
            MakeBar(1, open: 100m, high: 101m, low: 99m, close: 100m),
            MakeBar(2, open: 100m, high: 100.5m, low: 97.5m, close: 98m),
        };
        var strategy = new ManagedStopProbeStrategy { StopPoints = 2 };
        strategy.MaxBarsBack = 1;
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new StubCatalog()));
        var result = engine.RunWithLoadedSeries(Template(bars, strategy), [bars]);
        Assert.Equal(2, result.Fills.Count);
        Assert.Equal(98.0m, result.Fills[^1].Price.Value);
    }

    private static BarModeBacktestRequest Template(IReadOnlyList<Bar> bars, StrategyBase strategy) =>
        new()
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = bars[0].StartTimestamp,
            EndExclusive = bars[^1].EndTimestamp,
            SlippagePerUnit = 50m,
            PointValueTwd = 200m,
        };

    private static StrategyOrderIntent LimitIntent(StrategyOrderActionKind kind, decimal trigger) =>
        new(kind, 1, null, UtcNs(0), StrategyOrderExecutionStyle.Limit, trigger);

    private static StrategyOrderIntent StopIntent(StrategyOrderActionKind kind, decimal trigger) =>
        new(kind, 1, null, UtcNs(0), StrategyOrderExecutionStyle.Stop, trigger);

    private static UtcNanoseconds UtcNs(int index) =>
        new(DateTimeOffset.UnixEpoch.AddMinutes(index + 1).ToUnixTimeMilliseconds() * 1_000_000L);

    private static Bar MakeBar(int index, decimal open, decimal high, decimal low, decimal close)
    {
        var end = DateTimeOffset.UnixEpoch.AddMinutes(index + 1);
        var ns = end.ToUnixTimeMilliseconds() * 1_000_000L;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(open),
            High = new Price(high),
            Low = new Price(low),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(ns - 60_000_000_000L),
            EndTimestamp = new UtcNanoseconds(ns),
            IsClosed = true,
            Source = "test",
        };
    }

    private sealed class StopEntryProbeStrategy : StrategyBase
    {
        private readonly decimal _stop;

        public StopEntryProbeStrategy(decimal stop) => _stop = stop;

        protected override void OnBarUpdate()
        {
            if (Data1.CurrentBar == 0)
            {
                BuyNextBarAtStop(_stop);
            }
        }
    }

    private sealed class ManagedStopProbeStrategy : StrategyBase
    {
        public double StopPoints { get; set; }

        protected override void OnBarUpdate()
        {
            if (MarketPosition == 0)
            {
                Buy();
                return;
            }

            SetStopLoss(StopPoints);
        }
    }

    private sealed class StubCatalog : QuantTrading.Abstractions.IDataCatalog
    {
        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<Bar>();

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}