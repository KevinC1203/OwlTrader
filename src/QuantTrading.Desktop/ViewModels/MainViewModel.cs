namespace QuantTrading.Desktop.ViewModels;

using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;
using Microsoft.Win32;
using QuantTrading.Application;
using QuantTrading.DataCatalog.Import;
using QuantTrading.Domain;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly BacktestApplicationService _backtestService;
    private readonly TradingApplicationService _tradingService;
    private readonly CatalogImportApplicationService _importService;
    private string _statusText = "Ready";
    private string _resultText = string.Empty;
    private bool _isRunning;
    private AccountOption? _selectedAccount;
    private MarketDataImportProfile? _selectedImportProfile;
    private string _importSourceFilePath = string.Empty;
    private InstrumentOption? _selectedImportInstrument;

    public MainViewModel(
        BacktestApplicationService backtestService,
        TradingApplicationService tradingService,
        CatalogImportApplicationService importService,
        IEnumerable<MarketDataImportProfile> importProfiles,
        IEnumerable<InstrumentOption> importInstruments,
        ChartPanelViewModel chartPanel)
    {
        _backtestService = backtestService;
        _tradingService = tradingService;
        _importService = importService;
        ChartPanel = chartPanel;
        Accounts = [];
        ImportProfiles = new ObservableCollection<MarketDataImportProfile>(importProfiles);
        ImportInstruments = new ObservableCollection<InstrumentOption>(importInstruments);
        RunBacktestCommand = new RelayCommand(async _ => await RunBacktestAsync(), _ => !IsRunning);
        StartMultiAccountDemoCommand = new RelayCommand(async _ => await StartMultiAccountDemoAsync(), _ => !IsRunning);
        RefreshAccountViewCommand = new RelayCommand(async _ => await RefreshAccountViewAsync(), _ => !IsRunning);
        SubscribeSampleMarketDataCommand = new RelayCommand(async _ => await SubscribeSampleMarketDataAsync(), _ => !IsRunning && SelectedAccount is not null);
        SubmitSampleOrderCommand = new RelayCommand(async _ => await SubmitSampleOrderAsync(), _ => !IsRunning && SelectedAccount is not null);
        BrowseImportFileCommand = new RelayCommand(_ => BrowseImportFile(), _ => !IsRunning);
        RunImportCommand = new RelayCommand(async _ => await RunImportAsync(), _ => CanRunImport());
        SelectedImportProfile = ImportProfiles.FirstOrDefault();
        SelectedImportInstrument = ImportInstruments.FirstOrDefault();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ChartPanelViewModel ChartPanel { get; }

    public ObservableCollection<AccountOption> Accounts { get; }

    public ObservableCollection<MarketDataImportProfile> ImportProfiles { get; }

    public ObservableCollection<InstrumentOption> ImportInstruments { get; }

    public MarketDataImportProfile? SelectedImportProfile
    {
        get => _selectedImportProfile;
        set
        {
            if (SetField(ref _selectedImportProfile, value))
            {
                ((RelayCommand)RunImportCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public InstrumentOption? SelectedImportInstrument
    {
        get => _selectedImportInstrument;
        set
        {
            if (SetField(ref _selectedImportInstrument, value))
            {
                ((RelayCommand)RunImportCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public string ImportSourceFilePath
    {
        get => _importSourceFilePath;
        set
        {
            if (SetField(ref _importSourceFilePath, value))
            {
                ((RelayCommand)RunImportCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public AccountOption? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetField(ref _selectedAccount, value))
            {
                ChartPanel.SetSelectedAccountId(value?.AccountId.Value);
                ((RelayCommand)SubscribeSampleMarketDataCommand).RaiseCanExecuteChanged();
                ((RelayCommand)SubmitSampleOrderCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public string ResultText
    {
        get => _resultText;
        private set => SetField(ref _resultText, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetField(ref _isRunning, value))
            {
                ((RelayCommand)RunBacktestCommand).RaiseCanExecuteChanged();
                ((RelayCommand)StartMultiAccountDemoCommand).RaiseCanExecuteChanged();
                ((RelayCommand)RefreshAccountViewCommand).RaiseCanExecuteChanged();
                ((RelayCommand)SubscribeSampleMarketDataCommand).RaiseCanExecuteChanged();
                ((RelayCommand)SubmitSampleOrderCommand).RaiseCanExecuteChanged();
                ((RelayCommand)BrowseImportFileCommand).RaiseCanExecuteChanged();
                ((RelayCommand)RunImportCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public ICommand RunBacktestCommand { get; }

    public ICommand StartMultiAccountDemoCommand { get; }

    public ICommand RefreshAccountViewCommand { get; }

    public ICommand SubscribeSampleMarketDataCommand { get; }

    public ICommand SubmitSampleOrderCommand { get; }

    public ICommand BrowseImportFileCommand { get; }

    public ICommand RunImportCommand { get; }

    private bool CanRunImport() =>
        !IsRunning
        && SelectedImportProfile is not null
        && SelectedImportInstrument is not null
        && !string.IsNullOrWhiteSpace(ImportSourceFilePath)
        && File.Exists(ImportSourceFilePath);

    private Task BrowseImportFile()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Text and CSV files (*.csv;*.txt)|*.csv;*.txt|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() == true)
        {
            ImportSourceFilePath = dialog.FileName;
        }

        return Task.CompletedTask;
    }

    private async Task RunImportAsync()
    {
        if (SelectedImportProfile is null || SelectedImportInstrument is null)
        {
            return;
        }

        IsRunning = true;
        StatusText = "Importing market data...";
        try
        {
            var profilesDir = CatalogImportApplicationService.DefaultImportProfilesDirectory(FindRepoRootForImport());
            var profilePath = Directory.EnumerateFiles(profilesDir, "*.json")
                .FirstOrDefault(file =>
                    string.Equals(
                        ImportProfileLoader.LoadFromFile(file).ProfileId,
                        SelectedImportProfile.ProfileId,
                        StringComparison.Ordinal))
                ?? throw new FileNotFoundException($"Profile file for '{SelectedImportProfile.ProfileId}' was not found.");

            var request = new CatalogImportRequest
            {
                ProfilePath = profilePath,
                SourceFilePath = ImportSourceFilePath,
                InstrumentId = SelectedImportInstrument.InstrumentId,
            };
            var result = await _importService.ImportAsync(request, null, CancellationToken.None).ConfigureAwait(true);
            var sb = new StringBuilder();
            sb.AppendLine($"Accepted rows: {result.AcceptedRows}");
            sb.AppendLine($"Rejected rows: {result.RejectedRows}");
            sb.AppendLine($"Parquet: {result.OutputParquetPath ?? "(not written)"}");
            sb.AppendLine($"Manifest version: {result.DatasetManifestVersion}");
            sb.AppendLine("Issues (first 10):");
            foreach (var issue in result.ValidationReport.Issues.Take(10))
            {
                sb.AppendLine($"  [{issue.Code}] line {issue.SourceLine}: {issue.Message}");
            }

            ResultText = sb.ToString();
            StatusText = result.Succeeded ? "Import completed" : "Import completed with validation issues";
        }
        catch (Exception ex)
        {
            StatusText = "Import failed";
            ResultText = ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private static string FindRepoRootForImport()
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

        return Directory.GetCurrentDirectory();
    }

    private async Task RunBacktestAsync()
    {
        IsRunning = true;
        StatusText = "Running backtest...";
        try
        {
            var request = new BacktestRequest
            {
                StrategyId = new StrategyId("limit-on-first-trade"),
                StrategyParameters = new Dictionary<string, string> { ["limit"] = "20000" },
                Instruments = [new InstrumentId("TX")],
                BarTypes = [new BarType("1m")],
                StartInclusive = new UtcNanoseconds(0),
                EndExclusive = new UtcNanoseconds(long.MaxValue / 2),
                InitialCapital = new Money(1_000_000),
                AccountCurrency = "TWD",
                FeeModelConfiguration = "fees=0",
                SlippageModelConfiguration = "slippage=0",
                FillModelConfiguration = "slippage=1",
                DataManifestVersion = "mvp",
            };
            var result = await _backtestService.RunAsync(request, null, CancellationToken.None).ConfigureAwait(true);
            ResultText = $"Orders: {result.Orders.Count}, Fills: {result.Fills.Count}, RealizedPnL: {result.RealizedPnL.Value}\n\n{result.ReproducibilityManifest}";
            StatusText = "Backtest completed";
        }
        catch (Exception ex)
        {
            StatusText = "Backtest failed";
            ResultText = ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task StartMultiAccountDemoAsync()
    {
        IsRunning = true;
        StatusText = "Starting multi-broker demo...";
        try
        {
            await _tradingService.StartMultiBrokerDemoAsync(CancellationToken.None).ConfigureAwait(true);
            Accounts.Clear();
            foreach (var account in _tradingService.GetTradingAccounts())
            {
                Accounts.Add(new AccountOption(account.AccountId, account.DisplayName));
            }

            SelectedAccount = Accounts.FirstOrDefault();
            StatusText = "Multi-account demo running";
            await RefreshAccountViewAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = "Demo start failed";
            ResultText = ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private Task RefreshAccountViewAsync()
    {
        if (SelectedAccount is null)
        {
            ResultText = "Select an account.";
            return Task.CompletedTask;
        }

        try
        {
            var accountId = SelectedAccount.AccountId;
            var positions = _tradingService.GetPositions(accountId);
            var openOrders = _tradingService.GetOpenOrders(accountId);
            var snapshot = _tradingService.GetAccountSnapshot(accountId);
            ResultText =
                $"Account: {SelectedAccount.DisplayName} ({accountId})\n"
                + $"Positions: {positions.Count}, Open orders: {openOrders.Count}\n"
                + $"Equity: {snapshot?.Equity.Value.ToString() ?? "n/a"}\n";
            StatusText = "Account view refreshed";
        }
        catch (Exception ex)
        {
            ResultText = ex.Message;
        }

        return Task.CompletedTask;
    }

    private async Task SubscribeSampleMarketDataAsync()
    {
        if (SelectedAccount is null)
        {
            return;
        }

        IsRunning = true;
        StatusText = "Subscribing market data...";
        try
        {
            await _tradingService
                .SubscribeMarketDataAsync(
                    SelectedAccount.AccountId,
                    new InstrumentId("TX"),
                    MarketDataType.Trade,
                    CancellationToken.None)
                .ConfigureAwait(true);
            StatusText = "Subscribed TX trade for selected account";
            ResultText = $"Subscribed {SelectedAccount.DisplayName} → TX trade feed (example adapter posts one tick).";
        }
        catch (Exception ex)
        {
            StatusText = "Subscribe failed";
            ResultText = ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task SubmitSampleOrderAsync()
    {
        if (SelectedAccount is null)
        {
            return;
        }

        IsRunning = true;
        StatusText = "Submitting sample order...";
        try
        {
            var request = new OrderRequest
            {
                InstrumentId = new InstrumentId("TX"),
                Side = OrderSide.Buy,
                OrderType = OrderType.Limit,
                Quantity = new Quantity(1),
                LimitPrice = new Price(20000),
                StrategyId = new StrategyId("desktop-manual"),
                AccountId = SelectedAccount.AccountId,
                ClientOrderId = new ClientOrderId($"ui-{Guid.NewGuid():N}"),
            };
            _ = await _tradingService.SubmitManualOrderAsync(request, CancellationToken.None).ConfigureAwait(true);
            await Task.Delay(50, CancellationToken.None).ConfigureAwait(true);
            await RefreshAccountViewAsync().ConfigureAwait(true);
            StatusText = "Order submitted";
        }
        catch (Exception ex)
        {
            StatusText = "Order failed";
            ResultText = ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

public sealed record InstrumentOption(InstrumentId InstrumentId, string DisplayName);

internal sealed class RelayCommand : ICommand
{
    private readonly Func<object?, Task> _executeAsync;
    private readonly Predicate<object?>? _canExecute;

    public RelayCommand(Func<object?, Task> executeAsync, Predicate<object?>? canExecute = null)
    {
        _executeAsync = executeAsync;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public async void Execute(object? parameter) => await _executeAsync(parameter).ConfigureAwait(true);

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}