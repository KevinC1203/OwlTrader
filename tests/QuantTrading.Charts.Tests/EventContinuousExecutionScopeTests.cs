namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class EventContinuousExecutionScopeTests
{
    [Fact]
    public void REQ_EventContinuous_AC01_ExecutionAndChartScope_MatchEventResolverWithCatalog()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var customPath = Path.Combine(Path.GetTempPath(), $"owl-event-exec-{Guid.NewGuid():N}.json");
        var store = new SymbolSettingsStore(root, instruments, holidays, taifex, customPath);

        var eventConfig = new ContinuousFuturesConfig
        {
            RootSymbol = "TX",
            ContractMonths = [3, 6, 9, 12],
            ContractCodePrefix = "TXF",
            RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
            DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 5 },
            RolloverTime = new TimeOnly(13, 30),
            RolloverMode = CustomFuturesRolloverMode.Event,
            DaysOfHigher = 2,
            EventMetric = CustomFuturesEventMetric.Volume,
            TradingDaysPriorToExpiration = 5,
            BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            ContractRankNearest = 1,
        };

        var symbolDef = new SymbolDefinition
        {
            Symbol = "TX_EVENT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            IsContinuous = true,
            IsBuiltIn = false,
            ContinuousConfig = eventConfig,
        };
        store.SaveCustom(symbolDef);

        var catalog = new SeedBarCatalog();
        void SeedDaily(string outright, DateOnly day, decimal volume) =>
            catalog.Add(MakeDailyBar(outright, day, volume));

        SeedDaily("TX-202603", new DateOnly(2026, 2, 10), 100);
        SeedDaily("TX-202603", new DateOnly(2026, 2, 11), 100);
        SeedDaily("TX-202606", new DateOnly(2026, 2, 10), 500);
        SeedDaily("TX-202606", new DateOnly(2026, 2, 11), 500);

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var asOf = new DateTimeOffset(2026, 2, 12, 5, 0, 0, tz.GetUtcOffset(new DateTime(2026, 2, 12))).ToUniversalTime();

        var timeOnly = store.CreateContinuousResolver().ResolveActiveContract(symbolDef with
        {
            ContinuousConfig = eventConfig with { RolloverMode = CustomFuturesRolloverMode.Time },
        }, asOf);
        var eventActive = store.CreateContinuousResolver(catalog).ResolveActiveContract(symbolDef, asOf);

        Assert.NotEqual(timeOnly.OutrightInstrumentId, eventActive.OutrightInstrumentId);

        var executable = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(
            store,
            "TX_EVENT",
            asOf,
            metricsCatalog: catalog);
        Assert.Equal(eventActive.OutrightInstrumentId, executable);

        var scope = ChartSymbolScopeHelper.TryBuildScope(store, "TX_EVENT", asOf, catalog);
        Assert.NotNull(scope);
        Assert.Contains(eventActive.OutrightInstrumentId, scope!.Aliases);

        File.Delete(customPath);
    }

    private static Bar MakeDailyBar(string instrumentId, DateOnly day, decimal volume)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var endLocal = day.ToDateTime(new TimeOnly(13, 45));
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(endLocal, DateTimeKind.Unspecified), tz);
        var endNs = new UtcNanoseconds(new DateTimeOffset(endUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L);
        return new Bar
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = BarAggregation.OneDay,
            StartTimestamp = new UtcNanoseconds(endNs.Value - 86_400_000_000_000L),
            EndTimestamp = endNs,
            Open = new Price(100),
            High = new Price(101),
            Low = new Price(99),
            Close = new Price(100),
            Volume = new Quantity(volume),
            IsClosed = true,
            Source = instrumentId,
        };
    }

    private sealed class SeedBarCatalog : IDataCatalog
    {
        private readonly List<Bar> _bars = [];

        public void Add(Bar bar) => _bars.Add(bar);

        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken)
        {
            var rows = _bars.Where(b =>
                string.Equals(b.InstrumentId.Value, query.InstrumentId.Value, StringComparison.OrdinalIgnoreCase)
                && string.Equals(b.BarType.Value, query.BarType.Value, StringComparison.OrdinalIgnoreCase)
                && b.StartTimestamp.Value < query.EndExclusive.Value
                && b.EndTimestamp.Value > query.StartInclusive.Value);
            return rows.OrderBy(b => b.EndTimestamp.Value).ToAsyncEnumerable();
        }

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}