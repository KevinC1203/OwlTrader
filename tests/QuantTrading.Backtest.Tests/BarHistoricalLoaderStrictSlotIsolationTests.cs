namespace QuantTrading.Backtest.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BarHistoricalLoaderStrictSlotIsolationTests
{
    [Fact]
    public async Task REQ_SymbolParity_AC11_StrictSlot_EmptyCustom_DoesNotLeakFromFubon()
    {
        var env = StrictLoaderEnvironment.Create();
        env.Store.SaveCustom(new SymbolDefinition
        {
            Symbol = "TX",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
        });

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("TX", ts, 21_000m), CatalogDataSourceIds.Fubon);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("TX", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Empty(bars);
    }

    [Fact]
    public async Task REQ_SymbolParity_AC12_StrictSlot_CustomLoadsOnlyAfterManualImport()
    {
        var env = StrictLoaderEnvironment.Create();
        env.Store.SaveCustom(new SymbolDefinition
        {
            Symbol = "TX",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
        });

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 2), tz);
        env.Catalog.Add(MakeMinuteBar("TX", ts, 21_000m), CatalogDataSourceIds.Fubon);
        env.Catalog.Add(MakeMinuteBar("TX", ts, 19_500m), CatalogDataSourceIds.Custom);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("TX", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Single(bars);
        Assert.Equal(19_500m, bars[0].Close.Value);
        Assert.Equal("TX", bars[0].InstrumentId.Value);
    }

    [Fact]
    public async Task REQ_SymbolParity_AC13_StrictSlot_StockCustom_DoesNotLeakFromFubon()
    {
        var env = StrictLoaderEnvironment.Create();
        env.Store.SaveCustom(new SymbolDefinition
        {
            Symbol = "2330",
            Exchange = "TWSE",
            AssetClass = SymbolAssetClass.Stock,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 1,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
        });

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 30), tz);
        env.Catalog.Add(MakeMinuteBar("2330", ts, 950m), CatalogDataSourceIds.Fubon);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var empty = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("2330", "1m", "regular"),
            start,
            end,
            null,
            CancellationToken.None);
        Assert.Empty(empty);

        env.Catalog.Add(MakeMinuteBar("2330", ts, 941m), CatalogDataSourceIds.Custom);
        var loaded = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("2330", "1m", "regular"),
            start,
            end,
            null,
            CancellationToken.None);
        Assert.Single(loaded);
        Assert.Equal(941m, loaded[0].Close.Value);
    }

    private static UtcNanoseconds TaipeiNs(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        return new UtcNanoseconds(new DateTimeOffset(local, offset).ToUniversalTime().ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static Bar MakeMinuteBar(string instrumentId, UtcNanoseconds end, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(end.Value - 60_000_000_000L),
            EndTimestamp = end,
            Open = new Price(close - 1),
            High = new Price(close + 1),
            Low = new Price(close - 2),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = instrumentId,
        };

    private sealed class StrictLoaderEnvironment
    {
        public required MemoryBarCatalog Catalog { get; init; }

        public required SymbolSettingsStore Store { get; init; }

        public required BarHistoricalLoader Loader { get; init; }

        public static StrictLoaderEnvironment Create()
        {
            var root = RepoRoot();
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
            var instruments = Path.Combine(root, "config", "instruments.taifex.json");
            var taifex = TaifexContractRollover.Load(instruments, holidays);
            var temp = Path.Combine(Path.GetTempPath(), $"owl-strict-{Guid.NewGuid():N}.json");
            var store = new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
            var catalog = new MemoryBarCatalog();
            return new StrictLoaderEnvironment
            {
                Catalog = catalog,
                Store = store,
                Loader = new BarHistoricalLoader(
                    catalog,
                    holidays,
                    store.TryGet,
                    store.CreateContinuousResolver(),
                    store.CreateCanonicalMapper(),
                    (sym, asOf) => store.TryResolveFrontMonthOutright(sym, asOf),
                    store.TryResolveBarStorageSlot),
            };
        }

        private static string RepoRoot() =>
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    }

    private sealed class MemoryBarCatalog : IDataCatalog
    {
        private readonly List<(string? StorageSourceId, Bar Bar)> _bars = [];

        public void Add(Bar bar, string? storageSourceId = null) => _bars.Add((storageSourceId, bar));

        public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(InstrumentQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Instrument>>([]);

        public Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CatalogImportResult> ImportFromProfileAsync(CatalogImportRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken)
        {
            var rows = _bars.Where(pair =>
                MatchesStorage(query.StorageSourceId, pair.StorageSourceId)
                && string.Equals(pair.Bar.InstrumentId.Value, query.InstrumentId.Value, StringComparison.OrdinalIgnoreCase)
                && string.Equals(pair.Bar.BarType.Value, query.BarType.Value, StringComparison.OrdinalIgnoreCase)
                && pair.Bar.StartTimestamp.Value < query.EndExclusive.Value
                && pair.Bar.EndTimestamp.Value > query.StartInclusive.Value)
                .Select(pair => pair.Bar);
            return rows.OrderBy(b => b.EndTimestamp.Value).ToAsyncEnumerable();

        static bool MatchesStorage(string? querySource, string? rowSource)
        {
            var q = CatalogDataSourceIds.Normalize(querySource);
            var r = CatalogDataSourceIds.Normalize(rowSource);
            if (string.IsNullOrEmpty(q))
            {
                return string.IsNullOrEmpty(r);
            }

            return string.Equals(q, r, StringComparison.OrdinalIgnoreCase);
        }
        }

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();
    }
}