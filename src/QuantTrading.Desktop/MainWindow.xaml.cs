using System.IO;
using System.Windows;
using QuantTrading.Application;
using QuantTrading.DataCatalog.Import;
using QuantTrading.Desktop.ViewModels;

namespace QuantTrading.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var repoRoot = FindRepoRoot() ?? Directory.GetCurrentDirectory();
        var backtest = BacktestHostFactory.CreateDefault(repoRoot);
        var trading = new TradingApplicationService();
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(
            CatalogImportApplicationService.DefaultCatalogConfigPath(repoRoot),
            repoRoot);
        var importService = new CatalogImportApplicationService(catalogOptions);
        var profilesDir = CatalogImportApplicationService.DefaultImportProfilesDirectory(repoRoot);
        var profiles = ImportProfileLoader.LoadAllFromDirectory(profilesDir);
        var instruments = importService.GetInstrumentsAsync(CancellationToken.None).GetAwaiter().GetResult();
        var instrumentOptions = instruments
            .Select(i => new ViewModels.InstrumentOption(i.Id, i.Symbol))
            .OrderBy(i => i.DisplayName, StringComparer.Ordinal)
            .ToList();
        var chartPanel = new ChartPanelViewModel(trading, repoRoot);
        chartPanel.AttachWebView(ChartWebView);
        DataContext = new MainViewModel(backtest, trading, importService, profiles, instrumentOptions, chartPanel);
    }

    private static string? FindRepoRoot()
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

        return null;
    }
}