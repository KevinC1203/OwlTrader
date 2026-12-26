namespace QuantTrading.Charts.Tests;

using QuantTrading.Application;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class SymbolRuntimeSixGapsTests
{
    [Theory]
    [InlineData("MTX-202701")]
    [InlineData("TX-202703")]
    [InlineData("MXFA7")]
    [InlineData("2330")]
    [InlineData("NOPE")]
    public void REQ_Runtime_AC01_UnregisteredSymbols_ReturnNullStorageSlot(string symbol)
    {
        var store = CreateStore();
        Assert.Null(store.TryResolveBarStorageSlot(symbol));
    }

    [Fact]
    public void REQ_Runtime_AC02_CustomExecutionSymbol_ResolvesBrokerMonth_NotDisplayName()
    {
        var store = CreateStore();
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX2",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "MXFB7",
        });

        var asOf = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var executable = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(store, "MY_TX2", asOf);
        Assert.Equal("MTX-202702", executable);
    }

    [Fact]
    public void REQ_Runtime_AC03_ChartScope_IncludesExecutableAndBrokerAlias()
    {
        var store = CreateStore();
        store.SaveCustom(new SymbolDefinition
        {
            Symbol = "MY_TX2",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 50,
            Currency = "TWD",
            StorageSourceId = CatalogDataSourceIds.Custom,
            ExecutionSymbol = "MXFB7",
        });
        var scope = ChartSymbolScopeHelper.TryBuildScope(store, "MY_TX2", DateTimeOffset.UtcNow);
        Assert.NotNull(scope);
        Assert.Contains("MTX-202702", scope!.Aliases, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("MXFB7", scope.Aliases, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void REQ_Runtime_AC04_TxOutright_MarketData_IncludesBrokerMonthCode()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath());
        var md = specs.TryGetBrokerMarketDataSymbol(new InstrumentId("TX-202703"));
        Assert.Equal("TXFC7", md);
    }

    [Theory]
    [InlineData("TX012027", 2027, 1)]
    [InlineData("TX0127", 2027, 1)]
    public void REQ_Runtime_AC05_NumericTightMonthYear(string code, int year, int month)
    {
        var tx = new SymbolDictionaryEntry
        {
            SymbolRoot = "TX",
            Exchange = "TAIFEX",
            BigPointValue = 200,
            MonthCodeScheme = FuturesMonthCodeScheme.Numeric,
            YearFormat = FuturesYearFormat.FourDigit,
        };
        var parsed = QuoteManagerSymbolParser.ParseForDictionary(code, tx, referenceYear: 2026);
        Assert.Equal("TX", parsed.SymbolRoot);
        Assert.Equal(year, parsed.ExpiryYear);
        Assert.Equal(month, parsed.ExpiryMonth);
    }

    [Fact]
    public void REQ_Runtime_AC06_DictionaryStore_PreservesExplicitAuto_OnReload()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owl-dict-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(
                path,
                """
                {
                  "version": "1",
                  "entries": [
                    {
                      "symbolRoot": "TXF",
                      "exchange": "TAIFEX",
                      "currency": "TWD",
                      "priceScaleDenominator": 1,
                      "minMovement": 1,
                      "bigPointValue": 200,
                      "monthCodeScheme": "auto",
                      "yearFormat": "auto"
                    }
                  ]
                }
                """);
            var store = new SymbolDictionaryStore(RepoRoot(), path);
            var entry = store.TryGet("TXF");
            Assert.NotNull(entry);
            Assert.Equal(FuturesMonthCodeScheme.Auto, entry!.MonthCodeScheme);
            Assert.Equal(FuturesYearFormat.Auto, entry.YearFormat);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task REQ_Runtime_AC07_LiveSubscribe_FlushesToCustomStorageSlot()
    {
        await using var harness = await LiveHarness.CreateAsync();
        harness.Catalog.Adopt(new FubonDirectoryEntry
        {
            InstrumentId = "MXFA7",
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = "MXFA7",
            Name = "mini",
            Product = "MXF",
            ContractMonth = "202701",
            Exchange = "TAIFEX",
        });
        await harness.Service.SubscribeAsync(
            "MY_TX",
            "regular",
            "MXFA7",
            CatalogDataSourceIds.Custom,
            "MY_TX",
            CancellationToken.None);

        var day = DateOnly.Parse(harness.TradingDay);
        var minuteOne = TaipeiLocalToNs(day.ToDateTime(new TimeOnly(9, 0)));
        var minuteTwo = minuteOne + 60_000_000_000L;
        harness.Gateway.PublishTrade(MarketDataCatalogTestsHarness.CreateTrade("MXFA7", minuteOne, 21000m));
        harness.Gateway.PublishTrade(MarketDataCatalogTestsHarness.CreateTrade("MXFA7", minuteTwo, 21001m));
        await Task.Delay(1_500);

        Assert.True(File.Exists(Path.Combine(
            harness.CatalogRoot,
            "ticks",
            CatalogDataSourceIds.Custom,
            "MY_TX",
            "data.parquet")));
        Assert.True(File.Exists(Path.Combine(
            harness.CatalogRoot,
            "bars",
            CatalogDataSourceIds.Custom,
            "MY_TX",
            "1m",
            "data.parquet")));
    }

    private static SymbolSettingsStore CreateStore()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var taifex = TaifexContractRollover.Load(instruments, holidays);
        var temp = Path.Combine(Path.GetTempPath(), $"owl-rt-{Guid.NewGuid():N}.json");
        return new SymbolSettingsStore(root, instruments, holidays, taifex, temp);
    }

    private static string InstrumentsPath() =>
        Path.Combine(RepoRoot(), "config", "instruments.taifex.json");

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static long TaipeiLocalToNs(DateTime local) =>
        new DateTimeOffset(
            DateTime.SpecifyKind(local, DateTimeKind.Unspecified),
            TimeSpan.FromHours(8)).ToUnixTimeMilliseconds() * 1_000_000L;

    private sealed class LiveHarness : IAsyncDisposable
    {
        public required MarketDataCatalogApplicationService Service { get; init; }

        public required FixtureFubonQuoteGateway Gateway { get; init; }

        public required LocalInstrumentCatalogStore Catalog { get; init; }

        public required string CatalogRoot { get; init; }

        public required string TradingDay { get; init; }

        public static async Task<LiveHarness> CreateAsync()
        {
            var repoRoot = RepoRoot();
            var root = Path.Combine(Path.GetTempPath(), "owl-live-" + Guid.NewGuid().ToString("N"));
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

            var gateway = new FixtureFubonQuoteGateway(directory: [], bars: []);
            var service = new MarketDataCatalogApplicationService(
                new DataCatalogOptions { RootDirectory = catalogRoot, InstrumentsConfigPath = instrumentsPath },
                Path.Combine(root, "instruments.catalog.json"),
                holidayPath,
                gateway,
                () => false);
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
            return new LiveHarness
            {
                Service = service,
                Gateway = gateway,
                Catalog = service.LocalCatalog,
                CatalogRoot = catalogRoot,
                TradingDay = day.ToString("yyyy-MM-dd"),
            };
        }

        public async ValueTask DisposeAsync() => await Service.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Exposes CreateTrade for sibling test harnesses.</summary>
internal static class MarketDataCatalogTestsHarness
{
    public static TradeTick CreateTrade(string instrumentId, long eventNs, decimal price) =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            Price = new Price(price),
            Quantity = new Quantity(1),
            EventTimestamp = new UtcNanoseconds(eventNs),
            IsTrial = false,
            ReceiveTimestamp = new UtcNanoseconds(eventNs),
        };
}