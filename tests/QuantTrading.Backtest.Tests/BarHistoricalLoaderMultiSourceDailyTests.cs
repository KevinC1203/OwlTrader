namespace QuantTrading.Backtest.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BarHistoricalLoaderMultiSourceDailyTests
{
    [Theory]
    [InlineData("MTX")]
    [InlineData("TX")]
    public async Task REQ_QuoteManager_AC06_DailyMultiSource_MergesFallbackExtraBars(string canonical)
    {
        var env = LoaderTestEnvironment.Create();
        SeedDailyMergeScenario(env, canonical);

        var start = new UtcNanoseconds(500);
        var end = new UtcNanoseconds(4_000);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig(canonical, "1d", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Equal(2, bars.Count);
        Assert.Equal(new[] { 100m, 101m }, bars.Select(b => b.Close.Value).ToArray());
        Assert.All(bars, b => string.Equals(b.InstrumentId.Value, canonical, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("MTX_CONT", "MTX")]
    [InlineData("TX_CONT", "TX")]
    public async Task REQ_QuoteManager_AC07_ContinuousDailySingleSource_LoadsPrimaryTaifexOnly(
        string continuousSymbol,
        string root)
    {
        var env = LoaderTestEnvironment.Create();
        env.Store.SaveCustom(BuildContinuous(continuousSymbol, root));
        env.RefreshLoader();
        SeedDailyMergeScenario(env, root);

        var start = new UtcNanoseconds(500);
        var end = new UtcNanoseconds(4_000);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig(continuousSymbol, "1d", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Equal(2, bars.Count);
        Assert.Equal(new[] { 100m, 101m }, bars.Select(b => b.Close.Value).ToArray());
    }

    private static void SeedDailyMergeScenario(LoaderTestEnvironment env, string canonical)
    {
        var taifexCode = canonical;
        var fubonCode = canonical switch
        {
            "MTX" => "MXF",
            "TX" => "TXF",
            _ => canonical,
        };

        env.Catalog.Add(MakeDailyBar(taifexCode, 1_000, 100m), CatalogDataSourceIds.Taifex);
        env.Catalog.Add(MakeDailyBar(taifexCode, 2_000, 101m), CatalogDataSourceIds.Taifex);
        env.Catalog.Add(MakeDailyBar(fubonCode, 1_000, 200m), CatalogDataSourceIds.Fubon);
        env.Catalog.Add(MakeDailyBar(fubonCode, 2_000, 201m), CatalogDataSourceIds.Fubon);
        env.Catalog.Add(MakeDailyBar(fubonCode, 3_000, 300m), CatalogDataSourceIds.Fubon);
    }

    private static SymbolDefinition BuildContinuous(string symbol, string root) =>
        new()
        {
            Symbol = symbol,
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = root == "TX" ? 200 : 50,
            Currency = "TWD",
            IsContinuous = true,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = root,
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = root == "TX" ? "TXF" : "MXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private static Bar MakeDailyBar(string instrumentId, long endNs, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = BarAggregation.OneDay,
            StartTimestamp = new UtcNanoseconds(endNs - 100),
            EndTimestamp = new UtcNanoseconds(endNs),
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = "test",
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
            var temp = Path.Combine(Path.GetTempPath(), $"owl-loader-daily-{Guid.NewGuid():N}.json");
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
        }

        public IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken) =>
            AsyncEnumerable.Empty<TradeTick>();

        private static bool MatchesStorage(string? querySource, string? rowSource)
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
}