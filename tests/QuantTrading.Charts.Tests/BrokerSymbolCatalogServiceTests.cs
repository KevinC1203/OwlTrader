using QuantTrading.Abstractions;
using QuantTrading.Charts;
using QuantTrading.Charts.Settings;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Charts.Tests;

public sealed class BrokerSymbolCatalogServiceTests
{
    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC09_WithoutProvider_SearchReturnsLocalSymbolsOnly()
    {
        var repoRoot = FindRepoRoot();
        var holidays = TaifexHolidayConfig.LoadForRepository(repoRoot);
        var store = new SymbolSettingsStore(repoRoot, null, holidays);
        var registry = ChartInstrumentRegistry.LoadFromFile(Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"));
        var service = new BrokerSymbolCatalogService(null, store, registry, marketData: null);

        var result = await service.SearchAsync("TX", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("supported").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("matches").GetArrayLength() > 0);
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC10_LocalContinuousSymbol_IsSearchable()
    {
        var repoRoot = FindRepoRoot();
        var holidays = TaifexHolidayConfig.LoadForRepository(repoRoot);
        var store = new SymbolSettingsStore(repoRoot, null, holidays);
        store.SaveCustom(new QuantTrading.Domain.SymbolDefinition
        {
            Symbol = "TX_CONT",
            DisplayName = "台指連續",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            SessionTimeZone = "Asia/Taipei",
            Sessions = QuantTrading.TradingCalendar.SymbolSessionTemplates.Resolve(
                QuantTrading.TradingCalendar.SymbolSessionTemplates.TaifexDayNight),
            IsContinuous = false,
        });
        var service = new BrokerSymbolCatalogService(null, store, registry: null, marketData: null);

        var result = await service.SearchAsync("台指", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.Contains("TX_CONT", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC11_GetBrokerSpec_Unsupported_ReturnsGracefulPayload()
    {
        var service = new BrokerSymbolCatalogService(broker: null);
        var payload = await service.GetBrokerSpecAsync("TXFA7", "TAIFEX", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("supported").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("found").GetBoolean());
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC21_ContinuousSymbol_OmitsBrokerDisplayName()
    {
        var repoRoot = FindRepoRoot();
        var holidays = TaifexHolidayConfig.LoadForRepository(repoRoot);
        var store = new SymbolSettingsStore(repoRoot, null, holidays);
        store.SaveCustom(new QuantTrading.Domain.SymbolDefinition
        {
            Symbol = "TX_CONT",
            DisplayName = "台指連續月",
            Exchange = "TAIFEX",
            PriceScaleDenominator = 1,
            MinMovement = 1,
            BigPointValue = 200,
            Currency = "TWD",
            SessionTimeZone = "Asia/Taipei",
            Sessions = QuantTrading.TradingCalendar.SymbolSessionTemplates.Resolve(
                QuantTrading.TradingCalendar.SymbolSessionTemplates.TaifexDayNight),
            IsContinuous = true,
            ContinuousConfig = new QuantTrading.Domain.ContinuousFuturesConfig
            {
                RootSymbol = "TX",
                ContractMonths = [3, 6, 9, 12],
                ContractCodePrefix = "TXF",
                RolloverRuleType = QuantTrading.Domain.CustomRolloverRuleKind.DaysBeforeExpiry,
                DaysBeforeExpiry = new QuantTrading.Domain.DaysBeforeExpiryRolloverRule { TradingDaysBeforeExpiry = 2 },
                RolloverTime = new TimeOnly(13, 30),
            },
        });
        var taifex = TaifexMarketDataSpecLookup.Load(Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"));
        var service = new BrokerSymbolCatalogService(
            new StubBrokerSpecProvider(),
            store,
            registry: null,
            marketData: null,
            taifex);

        var payload = await service.GetBrokerSpecAsync("TX_CONT", "TAIFEX", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("omitDisplayName").GetBoolean());
        if (doc.RootElement.GetProperty("spec").TryGetProperty("displayName", out var nameEl))
        {
            Assert.Equal(System.Text.Json.JsonValueKind.Null, nameEl.ValueKind);
        }
        Assert.Equal(200m, doc.RootElement.GetProperty("spec").GetProperty("bigPointValue").GetDecimal());
    }

    private sealed class StubBrokerSpecProvider : IBrokerSymbolSpecProvider
    {
        public ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolCatalogStatus(true, true, "Stub"));

        public ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<BrokerSymbolSearchHit>>(
                [new BrokerSymbolSearchHit("MXFA7", "小型臺指", "TAIFEX", "Futures", "MXFA7", "Stub")]);

        public ValueTask<BrokerSymbolSpecResult> GetSpecAsync(string symbol, string? exchange, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolSpecResult(true, true, "Stub", symbol, symbol, new BrokerSymbolSpecPatch
            {
                DisplayName = "臺股期貨017",
                BigPointValue = 200,
                MinMovement = 1,
                PriceScaleDenominator = 1,
                AssetClass = "Futures",
                Exchange = "TAIFEX",
                Currency = "TWD",
            }));
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC12_MergesBrokerHitsWithLocal()
    {
        var repoRoot = FindRepoRoot();
        var holidays = TaifexHolidayConfig.LoadForRepository(repoRoot);
        var store = new SymbolSettingsStore(repoRoot, null, holidays);
        var service = new BrokerSymbolCatalogService(new StubBrokerSpecProvider(), store, registry: null, marketData: null);

        var result = await service.SearchAsync("MXF", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.Contains("MXFA7", json, StringComparison.OrdinalIgnoreCase);
        Assert.True(json.Contains("supported", StringComparison.Ordinal));
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC22_SearchTsmcChineseName_RanksStock2330First()
    {
        var service = new BrokerSymbolCatalogService(new TsmcSearchStubBrokerSpecProvider(), null, registry: null, marketData: null);
        var result = await service.SearchAsync("台積電", CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var matches = doc.RootElement.GetProperty("matches");
        Assert.True(matches.GetArrayLength() >= 13);
        var firstSymbol = matches[0].GetProperty("symbol").GetString();
        Assert.Equal("2330", firstSymbol);
    }

    private sealed class TsmcSearchStubBrokerSpecProvider : IBrokerSymbolSpecProvider
    {
        public ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolCatalogStatus(true, true, "Stub"));

        public ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default)
        {
            _ = query;
            _ = cancellationToken;
            var hits = new List<BrokerSymbolSearchHit>();
            for (var i = 1; i <= 12; i++)
            {
                hits.Add(new BrokerSymbolSearchHit(
                    $"CDF{i:D3}",
                    $"台積電期貨{i:D3}",
                    "TAIFEX",
                    "Futures",
                    $"CDF{i:D3}",
                    "Stub"));
            }

            hits.Add(new BrokerSymbolSearchHit("2330", "台積電", "TWSE", "Stock", "2330", "Stub"));
            return ValueTask.FromResult<IReadOnlyList<BrokerSymbolSearchHit>>(hits);
        }

        public ValueTask<BrokerSymbolSpecResult> GetSpecAsync(string symbol, string? exchange, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolSpecResult(false, false, "Stub", symbol, symbol, null));
    }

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