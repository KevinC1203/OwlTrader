namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class OrderBacktestLiveParityTests
{
    [Theory]
    [InlineData("ESF2027", "ES-202701")]
    [InlineData("ESF27", "ES-202701")]
    [InlineData("ESF7", "ES-202701")]
    [InlineData("ES_F27", "ES-202701")]
    [InlineData("TXF_A27", "TX-202701")]
    [InlineData("TXF-A-7", "TX-202701")]
    public void REQ_Parity_AC01_BrokerContract_ResolvesCanonicalOutright(string brokerCode, string expected)
    {
        var store = CreateStore();
        var asOf = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var resolved = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(store, brokerCode, asOf);
        Assert.Equal(expected, resolved);
    }

    [Fact]
    public void REQ_Parity_AC02_CustomMyTx_Mxfb7_ResolvesMtx()
    {
        var store = CreateStore();
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "MXFB7",
        });

        var asOf = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var executable = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(store, "MY_TX", asOf);
        Assert.Equal("MTX-202702", executable);
    }

    [Fact]
    public void REQ_Parity_AC03_TryResolveMarketData_UsesExecutionSymbol()
    {
        var store = CreateStore();
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "MXFB7",
        });
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX2",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "MTX-202702",
        });
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_2330",
            Exchange = "TWSE",
            AssetClass = SymbolAssetClass.Stock,
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 1,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "2330",
        });

        var asOf = DateTimeOffset.UtcNow;
        Assert.Equal("MXFB7", SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(store, "MY_TX", asOf));
        Assert.Equal("MXFB7", SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(store, "MY_TX2", asOf));
        Assert.Equal("2330", SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(store, "MY_2330", asOf));
    }

    [Fact]
    public async Task REQ_Parity_AC04_ContinuousStitchedHistory_MergesLiveSlotBars()
    {
        var env = ContinuousLoaderEnvironment.Create();
        env.Store.SaveCustom(BuildTxContinuous());
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var decDay = new DateOnly(2026, 12, 10);
        for (var minute = 0; minute < 50; minute++)
        {
            var ts = TaipeiNs(decDay, new TimeOnly(9, minute), tz);
            env.Catalog.Add(MakeMinuteBar("TXFL6", ts, 17_000m + minute), CatalogDataSourceIds.Taifex);
        }

        for (var minute = 0; minute < 5; minute++)
        {
            var ts = TaipeiNs(new DateOnly(2026, 12, 26), new TimeOnly(9, minute), tz);
            env.Catalog.Add(MakeMinuteBar("TX", ts, 99_990m + minute), CatalogDataSourceIds.Taifex);
        }

        var start = TaipeiNs(decDay, new TimeOnly(9, 0), tz);
        var end = TaipeiNs(new DateOnly(2026, 12, 27), new TimeOnly(0, 0), tz);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("TX_CONT", "1m", "all"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.True(bars.Count >= 50);
        Assert.Contains(bars, b => b.Close.Value >= 99_990m);
    }

    [Fact]
    public async Task REQ_Parity_AC09_EmptyCustomContinuous_DoesNotLeakRootSlot()
    {
        var env = ContinuousLoaderEnvironment.Create();
        env.Store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            IsContinuous = true,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        });

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("TX", ts, 21_000m), CatalogDataSourceIds.Custom);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("MY_TX_CONT", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Empty(bars);
    }

    [Fact]
    public async Task REQ_Parity_AC05_CustomContinuousSlot_IsolatedFromRoot()
    {
        var env = ContinuousLoaderEnvironment.Create();
        env.Store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            IsContinuous = true,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        });

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("TX", ts, 21_000m), CatalogDataSourceIds.Custom);
        env.Catalog.Add(MakeMinuteBar("MY_TX_CONT", ts, 18_888m), CatalogDataSourceIds.Custom);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.Loader.LoadAsync(
            new BarDataSeriesConfig("MY_TX_CONT", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Contains(bars, b => b.Close.Value == 18_888m);
        Assert.DoesNotContain(bars, b => b.Close.Value == 21_000m);
    }

    [Fact]
    public async Task REQ_Parity_AC06_SubscribeTrades_DedupesSameHandlerVolume()
    {
        var gateway = new FixtureFubonQuoteGateway([], []);
        await gateway.ConnectAsync(new FubonNeoConnectionOptions
        {
            UserId = "u",
            Password = "p",
            CertPath = "c",
            CertPassword = "cp",
            BranchNo = "1",
            AccountNumber = "1",
            AccountName = "n",
            AccountType = "futopt",
        }, CancellationToken.None);
        var instrument = new FubonDirectoryEntry
        {
            InstrumentId = "MXFA7",
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = "MXFA7",
            Name = "mini",
            Product = "MXF",
            ContractMonth = "202701",
            Exchange = "TAIFEX",
        };

        Quantity seen = new(0);
        void Handler(TradeTick t) => seen = new Quantity(seen.Value + t.Quantity.Value);

        await gateway.SubscribeTradesAsync(instrument, "regular", Handler, CancellationToken.None);
        await gateway.SubscribeTradesAsync(instrument, "regular", Handler, CancellationToken.None);
        await gateway.SubscribeTradesAsync(instrument, "regular", Handler, CancellationToken.None);

        gateway.PublishTrade(new TradeTick
        {
            InstrumentId = new InstrumentId("MXFA7"),
            Price = new Price(1),
            Quantity = new Quantity(2),
            EventTimestamp = new UtcNanoseconds(1),
            ReceiveTimestamp = new UtcNanoseconds(1),
        });

        Assert.Equal(2m, seen.Value);
    }

    private static SymbolDefinition BuildTxContinuous() =>
        new()
        {
            Symbol = "TX_CONT",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            IsContinuous = true,
            StorageSourceId = CatalogDataSourceIds.Taifex,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private static SymbolSettingsStore CreateStore()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var temp = Path.Combine(Path.GetTempPath(), $"owl-parity-{Guid.NewGuid():N}.json");
        return new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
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

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private sealed class ContinuousLoaderEnvironment
    {
        public required MemoryBarCatalog Catalog { get; init; }

        public required SymbolSettingsStore Store { get; init; }

        public required BarHistoricalLoader Loader { get; init; }

        public static ContinuousLoaderEnvironment Create()
        {
            var root = RepoRoot();
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
            var instruments = Path.Combine(root, "config", "instruments.taifex.json");
            var taifex = TaifexContractRollover.Load(instruments, holidays);
            var temp = Path.Combine(Path.GetTempPath(), $"owl-cont-{Guid.NewGuid():N}.json");
            var store = new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
            var catalog = new MemoryBarCatalog();
            return new ContinuousLoaderEnvironment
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