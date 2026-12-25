namespace QuantTrading.Backtest.Tests;

using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Backtest.BarMode;
using QuantTrading.Charts;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Strategy;
using QuantTrading.Strategy.BuiltIn;

public sealed class BarModeReversalMarkersTests
{
    [Fact]
    public void REQ_BarMode_SmaCross_OnOscillatingSeries_ProducesAllFourMarkerKinds()
    {
        var bars = Enumerable.Range(0, 120).Select(OscillatingBar).ToList();
        var engine = new BarModeStrategyBacktestEngine(new BarHistoricalLoader(new EmptyCatalog()));
        var strategy = new SmaCrossStrategy { FastLength = 5, SlowLength = 12 };
        strategy.MaxBarsBack = 15;

        var result = engine.RunWithLoadedSeries(new BarModeBacktestRequest
        {
            Strategy = strategy,
            Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
            ReferenceSeries = [],
            StartInclusive = new UtcNanoseconds(0),
            EndExclusive = new UtcNanoseconds(1),
            CommissionPerUnit = 50m,
            DefaultOrderQuantity = 1,
        }, [bars]);

        var points = ChartTradePointMapper.FromFills(result.Fills, "backtest");
        var kinds = points.Select(p => p.Kind).ToHashSet();
        Assert.Contains(ChartTradePointKind.LongEntry, kinds);
        Assert.Contains(ChartTradePointKind.LongExit, kinds);
        Assert.Contains(ChartTradePointKind.ShortEntry, kinds);
        Assert.Contains(ChartTradePointKind.ShortExit, kinds);
    }

    [Fact]
    public void REQ_BarMode_SellShortWhileLong_OpensShortAfterClosingLong()
    {
        var pos = 0;
        var entry = 0m;
        var realized = 0m;
        var fees = 0m;
        var idx = 0;
        var fills = BarModeStrategyBacktestEngine.ExecuteIntent(
            new StrategyOrderIntent(StrategyOrderActionKind.Buy, 1, null, new UtcNanoseconds(0)),
            1,
            MakeFlatBar(10000m),
            new BarModeBacktestRequest
            {
                Strategy = new SmaCrossStrategy(),
                Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
                ReferenceSeries = [],
                StartInclusive = new UtcNanoseconds(0),
                EndExclusive = new UtcNanoseconds(1),
                CommissionPerUnit = 50m,
                PointValueTwd = 200m,
            },
            fillPriceOverride: null,
            ref pos,
            ref entry,
            ref realized,
            ref fees,
            ref idx);

        Assert.Equal(1, pos);
        Assert.Single(fills);

        var reverse = BarModeStrategyBacktestEngine.ExecuteIntent(
            new StrategyOrderIntent(StrategyOrderActionKind.SellShort, 2, null, new UtcNanoseconds(0)),
            2,
            MakeFlatBar(10000m),
            new BarModeBacktestRequest
            {
                Strategy = new SmaCrossStrategy(),
                Data1 = new BarDataSeriesConfig("TX", "1m", "all"),
                ReferenceSeries = [],
                StartInclusive = new UtcNanoseconds(0),
                EndExclusive = new UtcNanoseconds(1),
                CommissionPerUnit = 50m,
                PointValueTwd = 200m,
            },
            fillPriceOverride: null,
            ref pos,
            ref entry,
            ref realized,
            ref fees,
            ref idx);

        Assert.Equal(-2, pos);
        Assert.Equal(2, reverse.Count);
        Assert.Equal(200m, fees);
    }

    private static Bar OscillatingBar(int i)
    {
        var wave = (i % 30) < 15 ? i % 8 : 7 - (i % 8);
        var close = 10000m + wave * 15m;
        return MakeFlatBar(close, i);
    }

    private static Bar MakeFlatBar(decimal close, int i = 0) => new()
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

    private sealed class EmptyCatalog : QuantTrading.Abstractions.IDataCatalog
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