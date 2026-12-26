namespace QuantTrading.Charts.Tests;

using QuantTrading.Charts.Settings;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class BrokerSymbolCatalogCanonicalSearchTests
{
    [Fact]
    public async Task REQ_SourceMapping_AC06_SearchByExternalCode_ResolvesCanonicalMtx()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays);
        var service = new BrokerSymbolCatalogService(null, store);

        var payload = await service.SearchAsync("MXF", SymbolSearchSourceMode.All, CancellationToken.None);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        Assert.Contains("MTX", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REQ_SourceMapping_AC07_SearchLocalSource_FilterPreservesCanonical()
    {
        var root = RepoRoot();
        var holidays = TaifexHolidayCalendar.LoadFromDirectory(Path.Combine(root, "config"));
        var instruments = Path.Combine(root, "config", "instruments.taifex.json");
        var store = new SymbolSettingsStore(root, instruments, holidays);
        var service = new BrokerSymbolCatalogService(null, store);

        var all = await service.SearchAsync("MTX", SymbolSearchSourceMode.All, CancellationToken.None);
        var local = await service.SearchAsync("MTX", SymbolSearchSourceMode.Local, CancellationToken.None);
        var allJson = System.Text.Json.JsonSerializer.Serialize(all);
        var localJson = System.Text.Json.JsonSerializer.Serialize(local);
        Assert.Contains("MTX", allJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MTX", localJson, StringComparison.OrdinalIgnoreCase);
    }

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}