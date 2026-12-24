namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Application;
using QuantTrading.DataCatalog;

public static class ChartHostFactory
{
    public static ChartLoopbackHost Create(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        string? instrumentsConfigPath = null)
    {
        ArgumentNullException.ThrowIfNull(trading);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(chartsDistDirectory);

        var catalogConfigPath = CatalogImportApplicationService.DefaultCatalogConfigPath(repoRoot);
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(catalogConfigPath, repoRoot);
        var catalog = new ParquetDataCatalog(catalogOptions);
        var instrumentsPath = instrumentsConfigPath
            ?? Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
        var registry = ChartInstrumentRegistry.LoadFromFile(instrumentsPath);
        var read = new ChartReadService(catalog, registry);
        var trade = new ChartTradingService(
            trading,
            registry.Search(string.Empty).FirstOrDefault()?.Exchange ?? "TAIFEX");
        var liveHub = new ChartLiveBarHub(trading.TryGetActiveKernel);
        var defaultSymbol = registry.Search(string.Empty).FirstOrDefault()?.Symbol ?? "TX";
        var defaultExchange = registry.Search(string.Empty).FirstOrDefault()?.Exchange ?? "TAIFEX";
        return new ChartLoopbackHost(
            read,
            trade,
            liveHub,
            chartsDistDirectory,
            defaultSymbol,
            defaultExchange);
    }
}