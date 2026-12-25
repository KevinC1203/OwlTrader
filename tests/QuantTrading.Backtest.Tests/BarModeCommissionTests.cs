namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;

public sealed class BarModeCommissionTests
{
    [Fact]
    public void REQ_BarModeBacktest_AppliesCommissionAndSlippage()
    {
        var bars = Enumerable.Range(1, 20).Select(MakeBar).ToList();
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new StubCatalog()));
        var strategy = new BuyOnceProbe { MaxBarsBack = 5 };

        var result = engine.RunWithLoadedSeries(new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(1),
            CommissionPerUnit = 50m,
            SlippagePerUnit = 200m,
            PointValueTwd = 200m,
        }, [bars]);

        Assert.True(result.TotalFees > 0m);
        Assert.NotEmpty(result.Fills);
        var filledContracts = result.Fills.Sum(f => f.Quantity.Value);
        Assert.Equal(filledContracts * 50m, result.TotalFees);
    }

    [Fact]
    public void REQ_BarModeBacktest_NoCommissionOnNoOpExit()
    {
        var bar = MakeBar(1);
        var pos = 0;
        var entry = 0m;
        var realized = 0m;
        var fees = 0m;
        var idx = 0;
        var request = new BarModeBacktestRequest
        {
            Strategy = new BuyOnceProbe(),
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(1),
            CommissionPerUnit = 50m,
            PointValueTwd = 200m,
        };

        var fills = BarModeStrategyBacktestEngine.ExecuteIntent(
            new StrategyOrderIntent(StrategyOrderActionKind.ExitLong, 1, null, bar.EndTimestamp),
            1,
            bar,
            request,
            fillPriceOverride: null,
            ref pos,
            ref entry,
            ref realized,
            ref fees,
            ref idx);

        Assert.Empty(fills);
        Assert.Equal(0m, fees);
    }

    private sealed class BuyOnceProbe : StrategyBase
    {
        protected override void OnBarUpdate()
        {
            if (Data1.CurrentBar == MaxBarsBack - 1)
            {
                Buy(1);
            }
        }
    }

    private static Bar MakeBar(int i)
    {
        var close = 10000m + i;
        return new Bar
        {
            InstrumentId = new InstrumentId("TX"),
            BarType = BarAggregation.OneMinute,
            Open = new Price(close),
            High = new Price(close + 5),
            Low = new Price(close - 5),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = new UtcNanoseconds(i * 60_000_000_000L),
            EndTimestamp = new UtcNanoseconds((i + 1) * 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };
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