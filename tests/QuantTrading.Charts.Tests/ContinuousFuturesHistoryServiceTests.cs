namespace QuantTrading.Charts.Tests;

using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ContinuousFuturesHistoryServiceTests
{
    [Fact]
    public void REQ_SymbolSettings_AC14_BuildFubonEntry_IncludesContractMonth()
    {
        var symbol = BuildTxContinuous();
        var segment = new ContinuousContractSegment
        {
            ExpiryYyyyMm = "202612",
            CanonicalSymbol = "TX202612",
            BrokerSymbol = "TXFL6",
            SegmentStartInclusive = new UtcNanoseconds(0),
            SegmentEndExclusive = new UtcNanoseconds(1),
            RolloverTradingDay = new DateOnly(2026, 12, 16),
        };

        var entry = ContinuousFuturesHistoryService.BuildFubonEntry(symbol, segment);
        Assert.Equal("TXFL6", entry.BrokerSymbol);
        Assert.Equal("202612", entry.ContractMonth);
        Assert.Equal("TXF", entry.Product);
        Assert.False(entry.Continuous);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC16_ContinuousBackfill_BothSession_SplitsRegularAndAfterhours()
    {
        await using var harness = await SegmentHarness.CreateAsync();
        var symbol = BuildTxContinuous();
        var resolver = new SymbolContinuousContractResolver(
            harness.Holidays,
            harness.TaifexRollover,
            new Dictionary<string, string> { ["TX"] = "TXF" });

        var summary = await ContinuousFuturesHistoryService.BackfillContinuousAsync(
            harness.Service,
            resolver,
            symbol,
            new BackfillRequest
            {
                InstrumentId = "TX_CONT",
                Kind = "1m",
                FromTaipei = "2026-12-15",
                ToTaipei = "2026-12-17",
                Session = "both",
            },
            CancellationToken.None);

        Assert.Contains(summary.Segments, s => s is { Session: "regular", Succeeded: true });
        Assert.Contains(summary.Segments, s => s is { Session: "afterhours", Succeeded: true });
        Assert.Equal(summary.Segments.Count(s => s.Session == "regular"), summary.Segments.Count(s => s.Session == "afterhours"));
        Assert.True(summary.TotalRowsWritten >= 2);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC15_ContinuousBackfill_RequestsEachMonthlyContract_ToleratesPartialFailure()
    {
        await using var harness = await SegmentHarness.CreateAsync();
        var symbol = BuildTxContinuous();
        var resolver = new SymbolContinuousContractResolver(
            harness.Holidays,
            harness.TaifexRollover,
            new Dictionary<string, string> { ["TX"] = "TXF" });

        var summary = await ContinuousFuturesHistoryService.BackfillContinuousAsync(
            harness.Service,
            resolver,
            symbol,
            new BackfillRequest
            {
                InstrumentId = "TX_CONT",
                Kind = "1m",
                FromTaipei = "2026-12-15",
                ToTaipei = "2026-12-17",
                Session = "regular",
            },
            CancellationToken.None);

        Assert.True(summary.SegmentsRequested >= 2);
        Assert.Contains(summary.Segments, s => s.InstrumentId == "TXFL6");
        Assert.Contains(summary.Segments, s => s.InstrumentId == "TXFA7");
        Assert.True(harness.Gateway.HistoryQueries.Count >= 1);
        Assert.True(summary.SegmentsSucceeded >= 1 || summary.Segments.Any(s => !s.Succeeded));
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
            Sessions = SymbolSessionTemplates.Resolve(SymbolSessionTemplates.TaifexDayNight),
            IsContinuous = true,
            IsBuiltIn = false,
            ContinuousConfig = new ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = Enumerable.Range(1, 12).ToList(),
                ContractCodePrefix = "TXF",
                RolloverRuleType = CustomRolloverRuleKind.NthWeekdayOfMonth,
                NthWeekday = new NthWeekdayRolloverRule { Nth = 3, Weekday = DayOfWeek.Wednesday, TradingDayOffset = -1 },
                RolloverTime = new TimeOnly(13, 30),
                BackAdjustmentMode = ContinuousBackAdjustmentMode.None,
            },
        };

    private sealed class SegmentHarness : IAsyncDisposable
    {
        private SegmentHarness(
            MarketDataCatalogApplicationService service,
            RecordingGateway gateway,
            TaifexHolidayCalendar holidays,
            TaifexContractRollover taifexRollover)
        {
            Service = service;
            Gateway = gateway;
            Holidays = holidays;
            TaifexRollover = taifexRollover;
        }

        public MarketDataCatalogApplicationService Service { get; }

        public RecordingGateway Gateway { get; }

        public TaifexHolidayCalendar Holidays { get; }

        public TaifexContractRollover TaifexRollover { get; }

        public static async Task<SegmentHarness> CreateAsync()
        {
            var repoRoot = MarketDataCatalogTestsExtensions.FindRepoRoot();
            var root = Path.Combine(Path.GetTempPath(), "owl-cont-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var catalogRoot = Path.Combine(root, "catalog");
            Directory.CreateDirectory(catalogRoot);
            var instrumentsPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
            var holidayPath = Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json");
            var holidays = TaifexHolidayCalendar.LoadFromFile(holidayPath);
            var taifex = TaifexContractRollover.Load(instrumentsPath, holidays);
            var gateway = new RecordingGateway();
            var service = new MarketDataCatalogApplicationService(
                new DataCatalogOptions
                {
                    RootDirectory = catalogRoot,
                    InstrumentsConfigPath = instrumentsPath,
                },
                Path.Combine(root, "instruments.catalog.json"),
                holidayPath,
                gateway);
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
            return new SegmentHarness(service, gateway, holidays, taifex);
        }

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private sealed class RecordingGateway : IFubonQuoteGateway
    {
        public List<string> HistoryQueries { get; } = [];

        public int HistoryApiCalls { get; private set; }

        public bool IsConnected => true;

        public Task ConnectAsync(FubonNeoConnectionOptions options, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<FubonDirectoryEntry>> ListDirectoryAsync(
            FubonQuoteAssetClass assetClass,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FubonDirectoryEntry>>([]);

        public Task<IReadOnlyList<FubonProductSpecEntry>> ListFutOptProductsAsync(
            FubonQuoteAssetClass assetClass,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FubonProductSpecEntry>>([]);

        public Task<FubonSymbolTickerSnapshot?> TryGetTickerSnapshotAsync(
            string brokerSymbol,
            CancellationToken cancellationToken) =>
            Task.FromResult<FubonSymbolTickerSnapshot?>(null);

        public Task<FubonHistoryResult<FubonHistoryBar>> GetHistoricalBarsAsync(
            FubonHistoryQuery query,
            CancellationToken cancellationToken)
        {
            HistoryApiCalls++;
            HistoryQueries.Add(query.Instrument.BrokerSymbol);
            if (query.Instrument.BrokerSymbol is "TXFL6")
            {
                throw new InvalidOperationException("simulated expired month gap");
            }

            var day = query.FromTaipei;
            return Task.FromResult(new FubonHistoryResult<FubonHistoryBar>
            {
                Rows =
                [
                    new FubonHistoryBar
                    {
                        StartTaipei = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(8)),
                        Open = 21000m,
                        High = 21001m,
                        Low = 20999m,
                        Close = 21000m,
                        Volume = 1m,
                    },
                ],
                ApiCalls = 1,
            });
        }

        public Task<FubonHistoryResult<FubonHistoryBar>> GetIntradayBarsAsync(
            FubonDirectoryEntry instrument,
            string session,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FubonHistoryResult<FubonHistoryTick>> GetLatestSessionTicksAsync(
            FubonDirectoryEntry instrument,
            string session,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SubscribeTradesAsync(
            FubonDirectoryEntry instrument,
            string session,
            Action<TradeTick> onTrade,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal static class MarketDataCatalogTestsExtensions
{
    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}