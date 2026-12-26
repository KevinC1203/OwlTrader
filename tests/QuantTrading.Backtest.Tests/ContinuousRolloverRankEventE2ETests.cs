namespace QuantTrading.Backtest.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ContinuousRolloverRankEventE2ETests
{
    [Fact]
    public async Task REQ_Runtime_AC08_ContractRankNearest2_UsesSecondContractSegment()
    {
        var holidays = LoadHolidays();
        var symbol = BuildCustomContinuous(rank: 2);
        var resolver = new SymbolContinuousContractResolver(holidays);
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var rangeStart = TaipeiUtc(new DateOnly(2026, 1, 5), new TimeOnly(9, 0), tz);
        var rangeEnd = TaipeiUtc(new DateOnly(2026, 4, 1), new TimeOnly(9, 0), tz);
        var rank1 = resolver.GetSegmentsCoveringRange(symbol with
        {
            ContinuousConfig = symbol.ContinuousConfig! with { ContractRankNearest = 1 },
        }, rangeStart, rangeEnd);
        var rank2 = resolver.GetSegmentsCoveringRange(symbol, rangeStart, rangeEnd);
        Assert.NotEmpty(rank1);
        Assert.NotEmpty(rank2);
        Assert.NotEqual(rank1[0].ExpiryYyyyMm, rank2[0].ExpiryYyyyMm);

        var catalog = new MemoryBarCatalog();
        var secondId = $"{symbol.ContinuousConfig!.RootSymbol}-{rank2[0].ExpiryYyyyMm}";
        catalog.Add(MakeDailyBar(secondId, new DateOnly(2026, 1, 10), 101m));
        var loader = new BarHistoricalLoader(catalog, holidays, _ => symbol, resolver);
        var bars = await loader.LoadAsync(
            new BarDataSeriesConfig(symbol.Symbol, "1d", "both"),
            rangeStart,
            rangeEnd,
            null,
            CancellationToken.None);
        Assert.Single(bars);
        Assert.Contains(rank2[0].ExpiryYyyyMm, bars[0].Source, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ_Runtime_AC09_EventRolloverVolume_ShiiftsEarlierThanTimeMode()
    {
        var holidays = LoadHolidays();
        var eventConfig = BuildEventContinuousConfig(CustomFuturesEventMetric.Volume);
        var metrics = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        void Seed(string id, DateOnly day, decimal volume) => metrics[$"{id}|{day:yyyy-MM-dd}"] = volume;

        var resolverTime = new SymbolContinuousContractResolver(holidays);
        var symbolTime = BuildCustomContinuous(eventConfig with { RolloverMode = CustomFuturesRolloverMode.Time });
        var timeSegments = resolverTime.GetSegmentsCoveringRange(
            symbolTime,
            TaipeiUtc(new DateOnly(2026, 2, 1), TimeOnly.MinValue, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei")),
            TaipeiUtc(new DateOnly(2026, 5, 1), TimeOnly.MinValue, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei")));

        ContinuousDailyMetricsLoader loader = (id, _) =>
        {
            var list = new List<DatedCustomFuturesDailyMetrics>();
            for (var d = new DateOnly(2026, 1, 1); d <= new DateOnly(2026, 3, 31); d = holidays.AddTradingDays(d, 1))
            {
                if (metrics.TryGetValue($"{id}|{d:yyyy-MM-dd}", out var v))
                {
                    list.Add(new DatedCustomFuturesDailyMetrics(d, new CustomFuturesDailyMetrics(v, 0)));
                }
            }

            return list;
        };

        Seed("TX-202603", new DateOnly(2026, 2, 10), 100);
        Seed("TX-202603", new DateOnly(2026, 2, 11), 100);
        Seed("TX-202606", new DateOnly(2026, 2, 10), 200);
        Seed("TX-202606", new DateOnly(2026, 2, 11), 200);

        var resolverEvent = new SymbolContinuousContractResolver(holidays, dailyMetricsLoader: loader);
        var symbolEvent = BuildCustomContinuous(eventConfig with { RolloverMode = CustomFuturesRolloverMode.Event, DaysOfHigher = 2 });
        var eventSegments = resolverEvent.GetSegmentsCoveringRange(
            symbolEvent,
            TaipeiUtc(new DateOnly(2026, 2, 1), TimeOnly.MinValue, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei")),
            TaipeiUtc(new DateOnly(2026, 5, 1), TimeOnly.MinValue, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei")));

        Assert.NotEmpty(timeSegments);
        Assert.NotEmpty(eventSegments);
        Assert.True(eventSegments[0].RolloverTradingDay <= timeSegments[0].RolloverTradingDay);
    }

    private static SymbolDefinition BuildCustomContinuous(ContinuousFuturesConfig? config = null, int rank = 1) =>
        new()
        {
            Symbol = "TX_CUSTOM",
            Exchange = "CUSTOM",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            StorageSourceId = "custom",
            IsContinuous = true,
            SymbolRoot = "TX",
            ContinuousConfig = config ?? BuildEventContinuousConfig(CustomFuturesEventMetric.Volume) with
            {
                ContractRankNearest = rank,
            },
        };

    private static ContinuousFuturesConfig BuildEventContinuousConfig(CustomFuturesEventMetric metric) =>
        new()
        {
            RootSymbol = "TX",
            ContractMonths = [3, 6, 9, 12],
            RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
            DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 5 },
            RolloverTime = new TimeOnly(13, 30),
            RolloverMode = CustomFuturesRolloverMode.Event,
            DaysOfHigher = 2,
            EventMetric = metric,
            TradingDaysPriorToExpiration = 5,
            BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            ContractRankNearest = 1,
        };

    private static Bar MakeDailyBar(string instrumentId, DateOnly day, decimal close)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var start = TaipeiUtc(day, TimeOnly.MinValue, tz);
        var end = TaipeiUtc(day.AddDays(1), TimeOnly.MinValue, tz);
        return new Bar
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = BarAggregation.OneDay,
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1),
            StartTimestamp = start,
            EndTimestamp = end,
            IsClosed = true,
            Source = "test",
        };
    }

    private static UtcNanoseconds TaipeiUtc(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        return new UtcNanoseconds(new DateTimeOffset(local, offset).ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static TaifexHolidayCalendar LoadHolidays() =>
        TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(RepoRoot(), "config"));

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private sealed class MemoryBarCatalog : IDataCatalog
    {
        private readonly List<Bar> _bars = [];

        public void Add(Bar bar) => _bars.Add(bar);

        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken) =>
            _bars.Where(b =>
                string.Equals(b.InstrumentId.Value, query.InstrumentId.Value, StringComparison.OrdinalIgnoreCase)
                && string.Equals(b.BarType.Value, query.BarType.Value, StringComparison.OrdinalIgnoreCase)
                && b.StartTimestamp.Value < query.EndExclusive.Value
                && b.EndTimestamp.Value > query.StartInclusive.Value).ToAsyncEnumerable();

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}