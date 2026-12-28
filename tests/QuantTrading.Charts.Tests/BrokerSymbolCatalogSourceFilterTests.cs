using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Charts.Tests;

public sealed class BrokerSymbolCatalogSourceFilterTests
{
    [Fact]
    public async Task REQ_SymbolSettings_AC34_SearchLocal_ReturnsOnlyParquetCatalog()
    {
        var harness = await LocalHarness.CreateAsync();
        var result = await harness.Service.SearchAsync("TXF", SymbolSearchSourceMode.Local, CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var matches = doc.RootElement.GetProperty("matches");
        Assert.Equal(1, matches.GetArrayLength());
        Assert.Equal("TXFA6", matches[0].GetProperty("symbol").GetString());
        Assert.Equal("local", matches[0].GetProperty("source").GetString());
        Assert.Equal("本機", matches[0].GetProperty("sourceLabel").GetString());
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC35_SearchBroker_Disconnected_ReturnsHint()
    {
        var service = new BrokerSymbolCatalogService(new StubBrokerSpecProvider(), marketData: null);
        var payload = await service.SearchAsync("TX", SymbolSearchSourceMode.Broker, CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(0, doc.RootElement.GetProperty("matches").GetArrayLength());
        Assert.Equal("尚未連線富邦 API", doc.RootElement.GetProperty("brokerDisconnectedHint").GetString());
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC36_SearchBroker_Connected_ReturnsOnlyBrokerHits()
    {
        var connected = new ConnectedBrokerStub();
        var service = new BrokerSymbolCatalogService(connected, marketData: null);
        var payload = await service.SearchAsync("MXF", SymbolSearchSourceMode.Broker, CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var match = doc.RootElement.GetProperty("matches")[0];
        Assert.Equal("MXFA7", match.GetProperty("symbol").GetString());
        Assert.Equal("broker", match.GetProperty("source").GetString());
        Assert.Equal("富邦 API", match.GetProperty("sourceLabel").GetString());
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC41_SearchLocal_MTX_FindsMxfContract()
    {
        var harness = await LocalHarness.CreateAsync();
        harness.MarketData.LocalCatalog.UpsertTaifexFuture("MXFA7", "小型臺指", "MXF", "202601");
        Directory.CreateDirectory(Path.Combine(harness.MarketData.CatalogRootDirectory, "ticks", "MXFA7"));
        File.WriteAllText(
            Path.Combine(harness.MarketData.CatalogRootDirectory, "ticks", "MXFA7", "data.parquet"),
            "x");

        var json = System.Text.Json.JsonSerializer.Serialize(
            await harness.Service.SearchAsync("MTX", SymbolSearchSourceMode.Local, CancellationToken.None));
        Assert.Contains("MXFA7", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC37_SearchAll_MergesLocalAndBroker()
    {
        var harness = await LocalHarness.CreateAsync();
        var service = new BrokerSymbolCatalogService(new ConnectedBrokerStub(), marketData: harness.MarketData);
        var json = System.Text.Json.JsonSerializer.Serialize(
            await service.SearchAsync("TXF", SymbolSearchSourceMode.All, CancellationToken.None));
        Assert.Contains("TXFA6", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MXFA7", json, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class LocalHarness
    {
        public MarketDataCatalogApplicationService MarketData { get; private set; } = null!;

        public BrokerSymbolCatalogService Service { get; private set; } = null!;

        public static Task<LocalHarness> CreateAsync()
        {
            var repoRoot = FindRepoRoot();
            var root = Path.Combine(Path.GetTempPath(), "owl-search-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var catalogRoot = Path.Combine(root, "catalog");
            Directory.CreateDirectory(Path.Combine(catalogRoot, "bars", "TXFA6", "1m"));
            File.WriteAllText(Path.Combine(catalogRoot, "bars", "TXFA6", "1m", "data.parquet"), "x");
            var options = new DataCatalogOptions
            {
                RootDirectory = catalogRoot,
                InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            };
            var gateway = new QuantTrading.Adapters.Fubon.FixtureFubonQuoteGateway();
            var marketData = new MarketDataCatalogApplicationService(
                options,
                Path.Combine(root, "instruments.catalog.json"),
                Path.Combine(repoRoot, "docs", "config", "taifex-holidays-2026.json"),
                gateway,
                () => false);
            marketData.LocalCatalog.UpsertTaifexFuture("TXFA6", "臺股期貨", "TXF", "202601");
            var service = new BrokerSymbolCatalogService(null, marketData: marketData);
            return Task.FromResult(new LocalHarness { MarketData = marketData, Service = service });
        }
    }

    private sealed class ConnectedBrokerStub : IBrokerSymbolSpecProvider
    {
        public ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolCatalogStatus(true, true, "Stub"));

        public ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default)
        {
            _ = query;
            return ValueTask.FromResult<IReadOnlyList<BrokerSymbolSearchHit>>(
                [new BrokerSymbolSearchHit("MXFA7", "小型臺指", "TAIFEX", "Futures", "MXFA7", "Stub")]);
        }

        public ValueTask<BrokerSymbolSpecResult> GetSpecAsync(string symbol, string? exchange, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolSpecResult(false, false, "Stub", symbol, symbol, null));
    }

    private sealed class StubBrokerSpecProvider : IBrokerSymbolSpecProvider
    {
        public ValueTask<BrokerSymbolCatalogStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new BrokerSymbolCatalogStatus(true, false, "Stub"));

        public ValueTask<IReadOnlyList<BrokerSymbolSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<BrokerSymbolSearchHit>>([]);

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