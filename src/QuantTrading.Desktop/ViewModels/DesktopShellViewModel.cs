namespace QuantTrading.Desktop.ViewModels;

using System.IO;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using QuantTrading.Application;
using QuantTrading.Charts;
using QuantTrading.Charts.Settings;

public sealed class DesktopShellViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly TradingApplicationService _tradingService;
    private readonly string _repoRoot;
    private readonly INativeFileDialog _fileDialog;
    private ChartLoopbackHost? _host;
    private WebView2? _webView;
    private string _statusText = "Starting desktop shell...";

    public DesktopShellViewModel(
        TradingApplicationService tradingService,
        string repoRoot,
        INativeFileDialog fileDialog)
    {
        _tradingService = tradingService;
        _repoRoot = repoRoot;
        _fileDialog = fileDialog;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public void AttachWebView(WebView2 webView) => _webView = webView;

    public async Task StartAsync()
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

        _host = ChartHostFactory.CreateDesktop(_tradingService, _repoRoot, distPath, _fileDialog);
        await _host.StartAsync().ConfigureAwait(true);
        StatusText = $"Desktop host at {_host.BaseUri}";

        if (_webView is not null)
        {
            await EnsureWebViewAsync(_webView).ConfigureAwait(true);
            _webView.Source = new Uri(_host.BaseUri, "/index.html");
        }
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

        var script = $$"""
            window.__OWL_CHART_API__ = '{{_host.BaseUri}}';
            window.__OWL_CHART_ACCOUNT__ = '';
            window.__OWL_CHART_ARMED__ = false;
            window.__OWL_CHART_TRADE_MODE__ = 'analyzer';
            """;
        await core.ExecuteScriptAsync(script).ConfigureAwait(true);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync().ConfigureAwait(true);
            _host = null;
        }

        await _tradingService.StopAsync(CancellationToken.None).ConfigureAwait(true);
    }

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
