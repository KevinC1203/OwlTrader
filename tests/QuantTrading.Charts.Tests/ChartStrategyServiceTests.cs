using System.Text.Json;
using QuantTrading.Charts;
using QuantTrading.Charts.Settings;

namespace QuantTrading.Charts.Tests;

public sealed class ChartStrategyServiceTests
{
    [Fact]
    public void REQ005_ChartStrategies_PersistsThroughSettingsDocument()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), $"owl-strategies-{Guid.NewGuid():N}");
        try
        {
            var layout = new DesktopConfigLayout(root, repoRoot);
            var settings = new DesktopSettingsService(layout);
            var catalog = new QuantTrading.DataCatalog.ParquetDataCatalog(
                QuantTrading.Application.CatalogImportApplicationService.LoadCatalogOptions(layout.CatalogPath, repoRoot));
            var strategyCatalog = new QuantTrading.Strategy.StrategyCatalog();
            var service = new ChartStrategyService(settings, repoRoot, catalog, strategyCatalog);

            var entry = ChartStrategyService.CreateDefaultEntry("TX");
            entry.StartDateTaipei = "2026-01-01";
            entry.EndDateTaipei = "2026-01-02";
            var document = new ChartStrategyListDocument
            {
                SelectedEntryId = entry.Id,
                Entries = [entry],
            };

            service.SaveDocument(document);
            var reloaded = service.LoadDocument();

            Assert.Single(reloaded.Entries);
            Assert.Equal(entry.Id, reloaded.SelectedEntryId);
            Assert.Equal("sma-cross", reloaded.Entries[0].StrategyId);
            Assert.True(File.Exists(layout.ChartStrategiesPath));
            using var json = JsonDocument.Parse(File.ReadAllText(layout.ChartStrategiesPath));
            Assert.True(json.RootElement.TryGetProperty("entries", out var entries) && entries.GetArrayLength() == 1);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void REQ014_AC10_ChartStrategyCatalogBridge_ExcludesMultiSymbolScannerStrategies()
    {
        var strategyCatalog = new QuantTrading.Strategy.StrategyCatalog();
        var registered = ChartStrategyCatalogBridge.FromCatalog(strategyCatalog);

        Assert.Contains(registered, s => s.Id == "sma-cross");
        Assert.DoesNotContain(registered, s => s.Id == "calendar-spread-scanner");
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