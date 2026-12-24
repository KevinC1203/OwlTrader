namespace QuantTrading.Desktop.ViewModels;

using System.IO;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using QuantTrading.Application;
using QuantTrading.Charts;

public sealed class ChartPanelViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly TradingApplicationService _tradingService;
    private readonly string _repoRoot;
    private ChartLoopbackHost? _host;
    private WebView2? _webView;
    private string _statusText = "Chart idle";
    private bool _chartArmed;
    private bool _isHostRunning;

    public ChartPanelViewModel(TradingApplicationService tradingService, string repoRoot)
    {
        _tradingService = tradingService;
        _repoRoot = repoRoot;
        StartChartCommand = new RelayCommand(async _ => await StartChartAsync(), _ => !IsHostRunning);
        StopChartCommand = new RelayCommand(async _ => await StopChartAsync(), _ => IsHostRunning);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public bool ChartArmed
    {
        get => _chartArmed;
        set => SetField(ref _chartArmed, value);
    }

    public bool IsHostRunning
    {
        get => _isHostRunning;
        private set
        {
            if (SetField(ref _isHostRunning, value))
            {
                ((RelayCommand)StartChartCommand).RaiseCanExecuteChanged();
                ((RelayCommand)StopChartCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public ICommand StartChartCommand { get; }

    public ICommand StopChartCommand { get; }

    public void AttachWebView(WebView2 webView) => _webView = webView;

    public void SetSelectedAccountId(string? accountId) => _selectedAccountId = accountId;

    private string? _selectedAccountId;

    private async Task StartChartAsync()
    {
        var distPath = Path.Combine(AppContext.BaseDirectory, "charts-host", "dist");
        if (!Directory.Exists(distPath))
        {
            distPath = Path.Combine(_repoRoot, "src", "QuantTrading.Desktop", "charts-host", "dist");
        }

        if (!Directory.Exists(distPath))
        {
            StatusText = "charts-host dist missing; run npm run build in charts-host.";
            return;
        }

        await StopChartAsync().ConfigureAwait(true);
        _host = ChartHostFactory.Create(_tradingService, _repoRoot, distPath);
        await _host.StartAsync().ConfigureAwait(true);
        IsHostRunning = true;
        StatusText = $"Chart host at {_host.BaseUri}";

        if (_webView is not null)
        {
            await EnsureWebViewAsync(_webView).ConfigureAwait(true);
            var uri = new Uri(_host.BaseUri, "/index.html");
            _webView.Source = uri;
        }
    }

    private async Task StopChartAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync().ConfigureAwait(true);
            _host = null;
        }

        IsHostRunning = false;
        StatusText = "Chart stopped";
    }

    private async Task EnsureWebViewAsync(WebView2 webView)
    {
        if (webView.CoreWebView2 is not null)
        {
            await InjectBridgeScriptAsync(webView.CoreWebView2).ConfigureAwait(true);
            return;
        }

        await webView.EnsureCoreWebView2Async().ConfigureAwait(true);
        if (webView.CoreWebView2 is not null)
        {
            webView.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                if (webView.CoreWebView2 is not null)
                {
                    await InjectBridgeScriptAsync(webView.CoreWebView2).ConfigureAwait(true);
                }
            };
        }
    }

    private async Task InjectBridgeScriptAsync(CoreWebView2 core)
    {
        if (_host is null)
        {
            return;
        }

        var account = _selectedAccountId ?? string.Empty;
        var armed = ChartArmed ? "true" : "false";
        var script = $$"""
            window.__OWL_CHART_API__ = '{{_host.BaseUri}}';
            window.__OWL_CHART_ACCOUNT__ = '{{account}}';
            window.__OWL_CHART_ARMED__ = {{armed}};
            window.__OWL_CHART_TRADE_MODE__ = 'analyzer';
            """;
        await core.ExecuteScriptAsync(script).ConfigureAwait(true);
    }

    public async ValueTask DisposeAsync() => await StopChartAsync().ConfigureAwait(true);

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}