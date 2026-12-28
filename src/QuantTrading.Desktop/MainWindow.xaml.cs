using System.IO;
using System.Windows;
using QuantTrading.Application;
using QuantTrading.Charts.Settings;
using QuantTrading.Desktop.ViewModels;

namespace QuantTrading.Desktop;

public partial class MainWindow : Window
{
    private readonly DesktopShellViewModel _shell;

    public MainWindow()
    {
        InitializeComponent();
        var repoRoot = FindRepoRoot() ?? Directory.GetCurrentDirectory();
        var trading = new TradingApplicationService();
        _shell = new DesktopShellViewModel(trading, repoRoot, new WpfNativeFileDialog());
        _shell.AttachWebView(ChartWebView);
        DataContext = _shell;
        Loaded += OnLoadedAsync;
        Closed += async (_, _) => await _shell.DisposeAsync().ConfigureAwait(true);
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            await _shell.StartAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _shell.ShowFatalStartupError("OwlTrader startup failed", ex.ToString());
        }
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