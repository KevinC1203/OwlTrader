using System.IO;
using System.Windows;
using QuantTrading.Application;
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
        DataContext = new MainViewModel(backtest, trading);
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