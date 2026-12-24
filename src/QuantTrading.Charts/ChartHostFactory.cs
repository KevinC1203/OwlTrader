namespace QuantTrading.Charts;

using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;

public static class ChartHostFactory
{
    public static ChartLoopbackHost Create(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        string? instrumentsConfigPath = null)
    {
        return CreateCore(trading, repoRoot, chartsDistDirectory, instrumentsConfigPath, catalogConfigPath: null, desktop: null);
    }

    public static ChartLoopbackHost CreateDesktop(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        INativeFileDialog fileDialog,
        IDesktopSecretStore? secretStore = null,
        string? configRootDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(fileDialog);
        var layout = new DesktopConfigLayout(configRootDirectory ?? DesktopConfigLayout.DefaultRootDirectory(), repoRoot);
        var settings = new DesktopSettingsService(layout);
        var secrets = secretStore ?? DesktopSecretStoreFactory.CreateDefault();
        var runtime = new DesktopRuntimeService(trading, settings, secrets, repoRoot);
        var desktop = new DesktopHostServices
        {
            Settings = settings,
            Runtime = runtime,
            Secrets = secrets,
            FileDialog = fileDialog,
        };
        return CreateCore(
            trading,
            repoRoot,
            chartsDistDirectory,
            settings.ResolveInstrumentsPath(),
            layout.CatalogPath,
            desktop);
    }

    private static ChartLoopbackHost CreateCore(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        string? instrumentsConfigPath,
        string? catalogConfigPath,
        DesktopHostServices? desktop)
    {
        ArgumentNullException.ThrowIfNull(trading);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(chartsDistDirectory);

        var resolvedCatalogPath = catalogConfigPath ?? CatalogImportApplicationService.DefaultCatalogConfigPath(repoRoot);
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(resolvedCatalogPath, repoRoot);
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
            defaultExchange,
            desktop);
    }
}
