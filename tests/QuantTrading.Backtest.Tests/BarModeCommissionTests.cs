namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy.BuiltIn;

public sealed class BarModeCommissionTests
{
    [Fact]
    public void REQ_BarModeBacktest_AppliesCommissionAndSlippage()
    {
        var bars = Enumerable.Range(1, 80).Select(MakeBar).ToList();
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new StubCatalog()));
        var strategy = new SmaCrossStrategy { FastLength = 3, SlowLength = 6 };
        strategy.MaxBarsBack = 10;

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