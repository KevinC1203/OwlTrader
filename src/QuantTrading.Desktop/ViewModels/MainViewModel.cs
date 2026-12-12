namespace QuantTrading.Desktop.ViewModels;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using QuantTrading.Application;
using QuantTrading.Domain;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly BacktestApplicationService _backtestService;
    private string _statusText = "Ready";
    private string _resultText = string.Empty;
    private bool _isRunning;

    public MainViewModel(BacktestApplicationService backtestService)
    {
        _backtestService = backtestService;
        RunBacktestCommand = new RelayCommand(async _ => await RunBacktestAsync(), _ => !IsRunning);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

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
            }
        }
    }

    public ICommand RunBacktestCommand { get; }

    private async Task RunBacktestAsync()
    {
        IsRunning = true;
        StatusText = "Running backtest...";
        try
        {
            var request = new BacktestRequest
            {
                StrategyId = new StrategyId("limit-next-bar"),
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