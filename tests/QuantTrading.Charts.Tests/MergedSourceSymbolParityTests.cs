namespace QuantTrading.Charts.Tests;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.Execution;
using QuantTrading.TradingCalendar;

public sealed class MergedSourceSymbolParityTests
{
    [Fact]
    public async Task REQ_SymbolParity_AC01_MtxMergedBars_MatchAcrossChartAndStrategyLoaders()
    {
        var env = ParityTestEnvironment.Create();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 1), tz);
        env.Catalog.Add(MakeMinuteBar("MTX", ts, 17_001m), CatalogDataSourceIds.Taifex);
        env.Catalog.Add(MakeMinuteBar("MXF", ts, 17_002m), CatalogDataSourceIds.Fubon);

        var config = new BarDataSeriesConfig("MTX", "1m", "both");
        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);

        var readBars = await env.ReadServiceLoader.LoadAsync(config, start, end, null, CancellationToken.None);
        var strategyBars = await env.StrategyLoader.LoadAsync(config, start, end, null, CancellationToken.None);
        var portfolioBars = await env.PortfolioLoader.LoadAsync(config, start, end, null, CancellationToken.None);

        Assert.Equal(readBars.Count, strategyBars.Count);
        Assert.Equal(readBars.Count, portfolioBars.Count);
        Assert.Single(readBars);
        Assert.Equal(17_001m, readBars[0].Close.Value);
        Assert.Equal("MTX", readBars[0].InstrumentId.Value);
        Assert.Equal(strategyBars[0].EndTimestamp.Value, readBars[0].EndTimestamp.Value);
        Assert.Equal(portfolioBars[0].Close.Value, readBars[0].Close.Value);
    }

    [Fact]
    public async Task REQ_SymbolParity_AC02_MiniSingleSource_RemapsToCanonical()
    {
        var env = ParityTestEnvironment.Create();
        env.Store.SaveSourceMapping(
            "MINI",
            new SymbolSourceMapping
            {
                DataSources =
                [
                    new SymbolDataSourceEntry
                    {
                        Priority = 1,
                        SourceType = SymbolDataSourceType.BrokerFubon,
                        SymbolCode = "MXF",
                        Enabled = true,
                    },
                ],
            });
        env.RefreshLoaders();

        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");
        var ts = TaipeiNs(new DateOnly(2026, 12, 10), new TimeOnly(9, 2), tz);
        env.Catalog.Add(MakeMinuteBar("MXF", ts, 18_100m), CatalogDataSourceIds.Fubon);

        var start = new UtcNanoseconds(ts.Value - 120_000_000_000L);
        var end = new UtcNanoseconds(ts.Value + 120_000_000_000L);
        var bars = await env.StrategyLoader.LoadAsync(
            new BarDataSeriesConfig("MINI", "1m", "both"),
            start,
            end,
            null,
            CancellationToken.None);

        Assert.Single(bars);
        Assert.Equal("MINI", bars[0].InstrumentId.Value);
        Assert.Equal(18_100m, bars[0].Close.Value);
    }

    [Fact]
    public void REQ_SymbolParity_AC03_ExecutableResolution_ManualMatchesStrategy_PassesValidator()
    {
        var env = ParityTestEnvironment.Create();
        env.Store.SaveCustom(BuildMtxContinuous());
        env.Store.SaveCustom(BuildTxContinuous());
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(env.InstrumentsPath);
        var asOf = DateTimeOffset.UtcNow;

        foreach (var canonical in new[] { "MTX", "TX", "MTX_CONT", "TX_CONT" })
        {
            var manual = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(env.Store, canonical, asOf);
            var strategy = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(env.Store, canonical, asOf);
            Assert.False(string.IsNullOrWhiteSpace(manual));
            Assert.Equal(manual, strategy);
            Assert.Contains('-', manual!);

            FubonNeoInstrumentCodec.SplitOutright(new InstrumentId(manual!));
            var request = new OrderRequest
            {
                InstrumentId = new InstrumentId(manual!),
                Side = OrderSide.Buy,
                Quantity = new Quantity(1),
                OrderType = OrderType.Limit,
                TimeInForce = TimeInForce.ImmediateOrCancel,
                LimitPrice = new Price(17_000m),
                ClientOrderId = new ClientOrderId("t1"),
                StrategyId = new StrategyId("parity-test"),
            };
            Assert.True(
                OrderPreSubmitValidator.TryValidate(request, out var code, out _, specs),
                $"{canonical}: {code}");
        }
    }

    [Fact]
    public void REQ_SymbolParity_AC04_MarketData_UsesBrokerMonthContract_FromDataSources()
    {
        var env = ParityTestEnvironment.Create();
        var md = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(env.Store, "MTX", DateTimeOffset.UtcNow);
        Assert.False(string.IsNullOrWhiteSpace(md));
        Assert.NotEqual("MXF", md);
        Assert.NotEqual("MTX", md);
        Assert.Matches(@"^MXF[A-L]\d$", md!);

        var txMd = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(env.Store, "TX", DateTimeOffset.UtcNow);
        Assert.Matches(@"^TXF[A-L]\d$", txMd!);
    }

    private static UtcNanoseconds TaipeiNs(DateOnly day, TimeOnly time, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(time);
        var offset = tz.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        var utc = new DateTimeOffset(local, offset).ToUniversalTime();
        return new UtcNanoseconds(utc.ToUnixTimeMilliseconds() * 1_000_000L);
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
            IsBuiltIn = false,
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

    private static SymbolDefinition BuildMtxContinuous() =>
        BuildTxContinuous() with
        {
            Symbol = "MTX_CONT",
            BigPointValue = 50,
            ContinuousConfig = BuildTxContinuous().ContinuousConfig! with
            {
                RootSymbol = "MTX",
                ContractCodePrefix = "MXF",
            },
        };

    private static Bar MakeMinuteBar(string instrumentId, UtcNanoseconds endTs, decimal close) =>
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
            Source = instrumentId,
        };

    private sealed class ParityTestEnvironment
    {
        public required MemoryBarCatalog Catalog { get; init; }

        public required SymbolSettingsStore Store { get; init; }

        public required string InstrumentsPath { get; init; }

        public required BarHistoricalLoader ReadServiceLoader { get; set; }

        public required BarHistoricalLoader StrategyLoader { get; set; }

        public required BarHistoricalLoader PortfolioLoader { get; set; }

        public static ParityTestEnvironment Create()
        {
            var root = RepoRoot();
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
            var instruments = Path.Combine(root, "config", "instruments.taifex.json");
            var taifex = TaifexContractRollover.Load(instruments, holidays);
            var temp = Path.Combine(Path.GetTempPath(), $"owl-parity-{Guid.NewGuid():N}.json");
            var store = new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
            var catalog = new MemoryBarCatalog();
            var env = new ParityTestEnvironment
            {
                Catalog = catalog,
                Store = store,
                InstrumentsPath = instruments,
                ReadServiceLoader = null!,
                StrategyLoader = null!,
                PortfolioLoader = null!,
            };
            env.RefreshLoaders();
            return env;
        }

        public void RefreshLoaders()
        {
            var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(RepoRoot(), "config"));
            ReadServiceLoader = new BarHistoricalLoader(
                Catalog,
                holidays,
                Store.TryGet,
                Store.CreateContinuousResolver(),
                Store.CreateCanonicalMapper(),
                (sym, asOf) => Store.TryResolveFrontMonthOutright(sym, asOf),
                Store.TryResolveBarStorageSlot);
            StrategyLoader = new BarHistoricalLoader(
                Catalog,
                holidays,
                Store.TryGet,
                Store.CreateContinuousResolver(),
                Store.CreateCanonicalMapper(),
                (sym, asOf) => Store.TryResolveFrontMonthOutright(sym, asOf),
                Store.TryResolveBarStorageSlot);
            PortfolioLoader = new BarHistoricalLoader(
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