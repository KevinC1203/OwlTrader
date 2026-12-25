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
                DisplayName = "小型臺指",
                BigPointValue = 50,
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