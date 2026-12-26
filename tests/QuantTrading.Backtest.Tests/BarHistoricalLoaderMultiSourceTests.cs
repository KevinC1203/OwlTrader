namespace QuantTrading.Backtest.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BarHistoricalLoaderMultiSourceTests
{
    [Fact]
    public async Task REQ_SymbolParity_AC09_MtxChart_LoadsMonthlyBrokerBarsFromConfiguredSources()
    {
        var env = LoaderTestEnvironment.Create();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2027, 1, 5), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("MTX", ts, 17_050m), CatalogDataSourceIds.Taifex);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("MTX", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Single(bars);
        Assert.Equal(17_050m, bars[0].Close.Value);
        Assert.Equal("MTX", bars[0].InstrumentId.Value);
    }

    [Fact]
    public async Task REQ_SymbolParity_AC10_StrictSlot_IgnoresOtherSourcesEvenWhenEmpty()
    {
        var env = LoaderTestEnvironment.Create();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2027, 1, 5), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("MXFA7", ts, 17_001m, "fubon"), CatalogDataSourceIds.Fubon);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var empty = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("MTX", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);
        Assert.Empty(empty);

        env.Catalog.Add(MakeMinuteBar("MTX", ts, 17_000m, "rpt"), CatalogDataSourceIds.Taifex);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("MTX", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Single(bars);
        Assert.Equal(17_000m, bars[0].Close.Value);
    }

    private static SymbolDefinition BuildMtxContinuous() =>
        new()
        {
            Symbol = "MTX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            IsContinuous = true,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "MTX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "MXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private static UtcNanoseconds TaipeiNs(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        var utc = new DateTimeOffset(local, offset).ToUniversalTime();
        return new UtcNanoseconds(utc.ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static Bar MakeMinuteBar(string instrumentId, UtcNanoseconds endTs, decimal close, string source = "test") =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = BarAggregation.OneMinute,
            StartTimestamp = new UtcNanoseconds(endTs.Value - 60_000_000_000L),
            EndTimestamp = endTs,
            Open = new Price(close - 1),
            High = new Price(close + 1),
            Low = new Price(close - 2),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = source,
        };

    private sealed class LoaderTestEnvironment
    {
        public required MemoryBarCatalog Catalog { get; init; }

        public required SymbolSettingsStore Store { get; init; }

        public required BarHistoricalLoader Loader { get; set; }

        public static LoaderTestEnvironment Create()
        {
            var root = RepoRoot();
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
            var instruments = Path.Combine(root, "config", "instruments.taifex.json");
            var taifex = TaifexContractRollover.Load(instruments, holidays);
            var temp = Path.Combine(Path.GetTempPath(), $"owl-loader-{Guid.NewGuid():N}.json");
            var store = new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
            var env = new LoaderTestEnvironment
            {
                Catalog = new MemoryBarCatalog(),
                Store = store,
                Loader = null!,
            };
            env.RefreshLoader();
            return env;
        }

        public void RefreshLoader()
        {
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(RepoRoot(), "config"));
            Loader = new BarHistoricalLoader(
                Catalog,
                holidays,
                Store.TryGet,
                Store.CreateContinuousResolver(),
                Store.CreateCanonicalMapper(),
                (sym, asOf) => Store.TryResolveFrontMonthOutright(sym, asOf),
                Store.TryResolveBarStorageSlot);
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