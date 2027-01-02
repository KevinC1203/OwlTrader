using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.Charts;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Charts.Tests;

public sealed class MarketDataCatalogTests
{
    [Fact]
    public async Task REQ012_AC02_ContinuousSymbol_DoesNotWriteAuthoritativeParquet()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Continuous());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Service.BackfillAsync(
                new BackfillRequest
                {
                    InstrumentId = "TXF1!",
                    Kind = "1m",
                    FromTaipei = harness.TradingDay,
                    ToTaipei = harness.TradingDay,
                    Session = "regular",
                },
                CancellationToken.None));
        Assert.Contains("Continuous", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(harness.CatalogRoot, "bars", "TXF1!", "1m", "data.parquet")));
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC19_BackfillBothSessions_RunsRegularAndAfterhours()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Future());
        var result = await harness.Service.BackfillAllRequestedSessionsAsync(
            new BackfillRequest
            {
                InstrumentId = "TXFA6",
                Kind = "1m",
                FromTaipei = harness.TradingDay,
                ToTaipei = harness.TradingDay,
                Session = "both",
            },
            CancellationToken.None);

        Assert.Equal(2, result.Sessions.Count);
        Assert.Equal("completed", result.State);
        Assert.True(result.TotalRowsWritten >= 2);
        Assert.Contains(result.Sessions, s => s.Session == "regular");
        Assert.Contains(result.Sessions, s => s.Session == "afterhours");
    }

    [Fact]
    public async Task REQ012_AC04_CompleteCoverage_DoesNotCallHistoryApiAgain()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Future());
        var request = new BackfillRequest
        {
            InstrumentId = "TXFA6",
            Kind = "1m",
            FromTaipei = harness.TradingDay,
            ToTaipei = harness.TradingDay,
            Session = "regular",
        };
        await harness.Service.BackfillAsync(request, CancellationToken.None);
        var calls = harness.Gateway.HistoryApiCalls;
        Assert.True(calls > 0);
        await harness.Service.BackfillAsync(request, CancellationToken.None);
        Assert.Equal(calls, harness.Gateway.HistoryApiCalls);
    }

    [Fact]
    public async Task REQ012_AC05_TickBackfillBeforeLatestTradingDay_IsRejected()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Future());
        var earlier = DateOnly.Parse(harness.TradingDay).AddDays(-3).ToString("yyyy-MM-dd");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Service.BackfillAsync(
                new BackfillRequest
                {
                    InstrumentId = "TXFA6",
                    Kind = "tick",
                    FromTaipei = earlier,
                    ToTaipei = earlier,
                    Session = "regular",
                },
                CancellationToken.None));
        Assert.Contains("historical ticks", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REQ012_AC06_ChartRead_OneDayInterval_ReadsDailyParquet()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Future());
        await harness.Service.BackfillAsync(
            new BackfillRequest
            {
                InstrumentId = "TXFA6",
                Kind = "1d",
                FromTaipei = harness.TradingDay,
                ToTaipei = harness.TradingDay,
                Session = "regular",
            },
            CancellationToken.None);

        var catalog = new ParquetDataCatalog(new DataCatalogOptions
        {
            RootDirectory = harness.CatalogRoot,
            InstrumentsConfigPath = harness.InstrumentsPath,
        });
        var read = new ChartReadService(
            catalog,
            ChartInstrumentRegistry.LoadFromFile(harness.InstrumentsPath));
        var day = DateOnly.Parse(harness.TradingDay);
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var bars = await read.GetBarsAsync(
            "TXFA6",
            "TAIFEX",
            "1d",
            start,
            start + 86_400,
            null,
            CancellationToken.None);
        Assert.NotEmpty(bars);
        Assert.True(File.Exists(Path.Combine(harness.CatalogRoot, "bars", CatalogDataSourceIds.Fubon, "TXFA6", "1d", "data.parquet")));
    }

    [Fact]
    public async Task REQ012_AC07_QuoteSession_DoesNotStartLiveRuntime()
    {
        var runtimeActive = false;
        await using var harness = await Harness.CreateAsync(() => runtimeActive);
        Assert.False(harness.Service.IsTradingRuntimeActive);
        Assert.True(harness.Service.IsQuoteSessionActive);
        Assert.False(runtimeActive);
    }

    [Fact]
    public async Task REQ_Wave1_LiveClosedMinuteBars_AreReadableFromParquet()
    {
        await using var harness = await Harness.CreateAsync();
        harness.Catalog.Adopt(Future());
        await harness.Service.SubscribeAsync("TXFA6", "regular", CancellationToken.None);
        var day = DateOnly.Parse(harness.TradingDay);
        var minuteOne = TaipeiLocalToNs(day.ToDateTime(new TimeOnly(9, 0)));
        var minuteTwo = minuteOne + 60_000_000_000L;
        harness.Gateway.PublishTrade(CreateTrade("TXFA6", minuteOne, 21000m));
        harness.Gateway.PublishTrade(CreateTrade("TXFA6", minuteTwo, 21001m));
        await Task.Delay(1_500);
        var catalog = new ParquetDataCatalog(new DataCatalogOptions
        {
            RootDirectory = harness.CatalogRoot,
            InstrumentsConfigPath = harness.InstrumentsPath,
        });
        var bars = new List<Bar>();
        await foreach (var bar in catalog.ReadBarsAsync(
            new BarQuery
            {
                InstrumentId = new InstrumentId("TXFA6"),
                BarType = new BarType("1m"),
                StartInclusive = new UtcNanoseconds(minuteOne),
                EndExclusive = new UtcNanoseconds(minuteTwo + 60_000_000_000L),
                StorageSourceId = CatalogDataSourceIds.Fubon,
            },
            CancellationToken.None))
        {
            bars.Add(bar);
        }

        Assert.NotEmpty(bars);
        Assert.All(bars, b => Assert.True(b.IsClosed));
    }

    [Fact]
    public async Task REQ013_StockOrder_ExplicitDenyCallbackStillBlocks()
    {
        var trade = new ChartTradingService(new ThrowingTrading(), "TAIFEX")
        {
            DenyStockOrOption = symbol => symbol == "2330",
        };
        var result = await trade.PlaceOrderAsync(
            new ChartPlaceOrderRequest(
                "2330",
                "TWSE",
                "BUY",
                "MARKET",
                1m,
                null,
                null,
                "acct",
                "analyzer"),
            CancellationToken.None);
        Assert.False(result.Accepted);
        Assert.Equal("DENIED_ASSET", result.ErrorCode);
    }

    [Fact]
    public async Task REQ013_StockOrder_RoutesWhenDenyUnset()
    {
        var trading = new RecordingTrading();
        var trade = new ChartTradingService(trading, "TAIFEX");
        var result = await trade.PlaceOrderAsync(
            new ChartPlaceOrderRequest(
                "2330",
                "TWSE",
                "BUY",
                "LIMIT",
                1000m,
                500m,
                null,
                "acct",
                "analyzer"),
            CancellationToken.None);
        Assert.True(result.Accepted);
        Assert.Equal("2330", trading.LastRequest?.InstrumentId.Value);
    }

    private static FubonDirectoryEntry Future() =>
        new()
        {
            InstrumentId = "TXFA6",
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = "TXFA6",
            Name = "臺股期貨",
            Product = "TXF",
            ContractMonth = "202601",
            Exchange = "TAIFEX",
        };

    private static FubonDirectoryEntry Continuous() =>
        new()
        {
            InstrumentId = "TXF1!",
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = "TXF1!",
            Name = "連續月",
            Product = "TXF",
            Exchange = "TAIFEX",
            Continuous = true,
        };

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(
            MarketDataCatalogApplicationService service,
            FixtureFubonQuoteGateway gateway,
            LocalInstrumentCatalogStore catalog,
            string catalogRoot,
            string instrumentsPath,
            string tradingDay)
        {
            Service = service;
            Gateway = gateway;
            Catalog = catalog;
            CatalogRoot = catalogRoot;
            InstrumentsPath = instrumentsPath;
            TradingDay = tradingDay;
        }

        public MarketDataCatalogApplicationService Service { get; }

        public FixtureFubonQuoteGateway Gateway { get; }

        public LocalInstrumentCatalogStore Catalog { get; }

        public string CatalogRoot { get; }

        public string InstrumentsPath { get; }

        public string TradingDay { get; }

        public static async Task<Harness> CreateAsync(Func<bool>? runtimeActive = null)
        {
            var repoRoot = FindRepoRoot();
            var root = Path.Combine(Path.GetTempPath(), "owl-md-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var catalogRoot = Path.Combine(root, "catalog");
            Directory.CreateDirectory(catalogRoot);
            var instrumentsPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
            var holidayPath = Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json");
            var calendar = new TaifexTradingCalendar(TaifexHolidayCalendar.LoadFromFile(holidayPath));
            var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
            while (!calendar.IsTradingDay(day))
            {
                day = day.AddDays(-1);
            }

            var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(8));
            var gateway = new FixtureFubonQuoteGateway(
                directory: [Future(), Continuous()],
                bars: new Dictionary<string, List<FubonHistoryBar>>(StringComparer.Ordinal)
                {
                    [FixtureFubonQuoteGateway.BarKey("TXFA6", "1m", "regular")] =
                    [
                        new FubonHistoryBar
                        {
                            StartTaipei = start,
                            Open = 21000m,
                            High = 21001m,
                            Low = 20999m,
                            Close = 21000.5m,
                            Volume = 3m,
                        },
                    ],
                    [FixtureFubonQuoteGateway.BarKey("TXFA6", "1m", "afterhours")] =
                    [
                        new FubonHistoryBar
                        {
                            StartTaipei = new DateTimeOffset(day.ToDateTime(new TimeOnly(21, 0)), TimeSpan.FromHours(8)),
                            Open = 20990m,
                            High = 20995m,
                            Low = 20980m,
                            Close = 20992m,
                            Volume = 2m,
                        },
                    ],
                    [FixtureFubonQuoteGateway.BarKey("TXFA6", "1d", "regular")] =
                    [
                        new FubonHistoryBar
                        {
                            StartTaipei = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)),
                            Open = 21000m,
                            High = 21100m,
                            Low = 20900m,
                            Close = 21050m,
                            Volume = 100m,
                        },
                    ],
                });
            var service = new MarketDataCatalogApplicationService(
                new DataCatalogOptions
                {
                    RootDirectory = catalogRoot,
                    InstrumentsConfigPath = instrumentsPath,
                },
                Path.Combine(root, "instruments.catalog.json"),
                holidayPath,
                gateway,
                runtimeActive ?? (() => false));
            await service.StartQuoteSessionAsync(
                new FubonNeoConnectionOptions
                {
                    UserId = "u",
                    Password = "p",
                    CertPath = "c",
                    CertPassword = "cp",
                    BranchNo = "1",
                    AccountNumber = "1",
                    AccountName = "n",
                    AccountType = "futopt",
                },
                CancellationToken.None);
            return new Harness(
                service,
                gateway,
                service.LocalCatalog,
                catalogRoot,
                instrumentsPath,
                day.ToString("yyyy-MM-dd"));
        }

        public async ValueTask DisposeAsync() => await Service.DisposeAsync().ConfigureAwait(false);

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Repository root not found.");
        }
    }

    private static TradeTick CreateTrade(string instrumentId, long eventNs, decimal price) =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            Price = new Price(price),
            Quantity = new Quantity(1m),
            EventTimestamp = new UtcNanoseconds(eventNs),
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
        };

    private static long TaipeiLocalToNs(DateTime taipeiUnspecified)
    {
        var taipei = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(taipeiUnspecified, DateTimeKind.Unspecified), taipei);
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
    }

    private sealed class ThrowingTrading : ITradingApplicationService
    {
        public Task StartSimulationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<BrokerMarginSnapshot?>(null);

        public Task SubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task UnsubscribeMarketDataAsync(
            AccountId accountId,
            InstrumentId instrumentId,
            MarketDataType dataType,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;

        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("should not submit");

        public Task<ManualTradingResult> CancelManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<ManualTradingResult> ModifyManualOrderAsync(
            OrderId orderId,
            AccountId accountId,
            OrderModification modification,
            CancellationToken cancellationToken) =>
            Task.FromResult(ManualTradingResult.Accept(orderId.Value));

        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BrokerTradingSyncResult(true));

        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];

        public bool IsRuntimeActive => false;

        public bool IsMultiBrokerLiveRuntimeActive => false;

        public ITradingKernel? TryGetActiveKernel() => null;

        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);

        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(
            AccountId accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Fill>>([]);

        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() => [];

        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];

        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;

        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) => [];

        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];
    }

    private sealed class RecordingTrading : ITradingApplicationService
    {
        public OrderRequest? LastRequest { get; private set; }

        public Task<ManualTradingResult> SubmitManualOrderAsync(OrderRequest request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(ManualTradingResult.Accept("oid1"));
        }

        public Task StartSimulationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartMultiBrokerDemoAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartMultiBrokerAsync(MultiBrokerApplicationPaths paths, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartFubonNeoLiveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> ReconcileBrokerPositionsAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<BrokerMarginSnapshot?> GetBrokerMarginSnapshotAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult<BrokerMarginSnapshot?>(null);
        public Task SubscribeMarketDataAsync(AccountId accountId, InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UnsubscribeMarketDataAsync(AccountId accountId, InstrumentId instrumentId, MarketDataType dataType, CancellationToken cancellationToken) => Task.CompletedTask;
        public IDisposable AddOrderEventListener(Action<OrderEvent> listener) => NoOpDisposable.Instance;
        public MarketDataPoolHealthSnapshot? TryGetMarketDataPoolHealth() => null;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<ManualTradingResult> CancelManualOrderAsync(OrderId orderId, AccountId accountId, CancellationToken cancellationToken) => Task.FromResult(ManualTradingResult.Accept(orderId.Value));
        public Task<ManualTradingResult> ModifyManualOrderAsync(OrderId orderId, AccountId accountId, OrderModification modification, CancellationToken cancellationToken) => Task.FromResult(ManualTradingResult.Accept(orderId.Value));
        public Task<BrokerTradingSyncResult> SyncBrokerTradingStateAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult(new BrokerTradingSyncResult(true));
        public IReadOnlyList<Fill> GetRecordedFills(AccountId accountId) => [];
        public IReadOnlyList<TradingAccountBinding> GetTradingAccounts() => [];
        public IReadOnlyList<Position> GetPositions(AccountId accountId) => [];
        public AccountSnapshot? GetAccountSnapshot(AccountId accountId) => null;
        public IReadOnlyList<Order> GetOpenOrders(AccountId accountId) => [];
        public IReadOnlyList<Order> GetOrdersWithFills(AccountId accountId) => [];
        public bool IsRuntimeActive => false;
        public bool IsMultiBrokerLiveRuntimeActive => false;
        public ITradingKernel? TryGetActiveKernel() => null;
        public Task<IReadOnlyList<BrokerWorkingOrderSnapshot>> QueryBrokerWorkingOrdersAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerWorkingOrderSnapshot>>([]);
        public Task<IReadOnlyList<Fill>> QueryBrokerRecentFillsAsync(AccountId accountId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Fill>>([]);
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static NoOpDisposable Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
