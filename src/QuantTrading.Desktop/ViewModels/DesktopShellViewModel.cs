namespace QuantTrading.Desktop.ViewModels;

using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using QuantTrading.Application;
using QuantTrading.Charts;
using QuantTrading.Charts.Settings;
using QuantTrading.Desktop.ChartsHost;

public sealed class DesktopShellViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly TradingApplicationService _tradingService;
    private readonly string _repoRoot;
    private readonly INativeFileDialog _fileDialog;
    private ChartLoopbackHost? _host;
    private WebView2? _webView;
    private string _statusText = "Starting desktop shell...";
    private bool _isStartupErrorOverlayVisible;
    private string _startupErrorTitle = "Startup error";
    private string _startupErrorDetails = string.Empty;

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

    public bool IsStartupErrorOverlayVisible
    {
        get => _isStartupErrorOverlayVisible;
        private set => SetField(ref _isStartupErrorOverlayVisible, value);
    }

    public string StartupErrorTitle
    {
        get => _startupErrorTitle;
        private set => SetField(ref _startupErrorTitle, value);
    }

    public string StartupErrorDetails
    {
        get => _startupErrorDetails;
        private set => SetField(ref _startupErrorDetails, value);
    }

    public void AttachWebView(WebView2 webView) => _webView = webView;

    public void ShowFatalStartupError(string title, string details)
    {
        StartupErrorTitle = title;
        StartupErrorDetails = details;
        IsStartupErrorOverlayVisible = true;
        StatusText = title;
    }

    public async Task StartAsync()
    {
        try
        {
            await StartCoreAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await ReportStartupFailureAsync(
                "OwlTrader startup failed",
                ex.Message,
                ChartHostDistLocator.Resolve(AppContext.BaseDirectory, _repoRoot).CheckedPaths)
                .ConfigureAwait(true);
        }
    }

    private async Task StartCoreAsync()
    {
        IsStartupErrorOverlayVisible = false;
        var dist = ChartHostDistLocator.Resolve(AppContext.BaseDirectory, _repoRoot);

        if (_webView is not null)
        {
            var init = await ChartWebViewBootstrap.EnsureCoreWebView2Async(_webView).ConfigureAwait(true);
            if (!init.Success)
            {
                ShowWpfStartupError("WebView2 failed to initialize", init.ErrorMessage ?? "Unknown error.", dist.CheckedPaths);
                return;
            }
        }

        if (!dist.IsValid)
        {
            await ReportStartupFailureAsync(
                "Charts host build missing",
                dist.MissingReason ?? "dist/index.html not found.",
                dist.CheckedPaths).ConfigureAwait(true);
            return;
        }

        _host = ChartHostFactory.CreateDesktop(_tradingService, _repoRoot, dist.DistDirectory!, _fileDialog);
        await _host.StartAsync().ConfigureAwait(true);
        StatusText = $"Desktop host at {_host.BaseUri}";

        if (_webView is null)
        {
            return;
        }

        var core = _webView.CoreWebView2;
        if (core is null)
        {
            var init = await ChartWebViewBootstrap.EnsureCoreWebView2Async(_webView).ConfigureAwait(true);
            if (!init.Success)
            {
                ShowWpfStartupError("WebView2 failed to initialize", init.ErrorMessage ?? "Unknown error.", dist.CheckedPaths);
                return;
            }

            core = _webView.CoreWebView2;
        }

        if (core is not null)
        {
            core.NavigationCompleted += OnShellNavigationCompleted;
            await NavigateShellAsync(_webView, new Uri(_host.BaseUri, "/index.html")).ConfigureAwait(true);
        }
    }

    private async void OnShellNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_webView?.CoreWebView2 is null)
        {
            return;
        }

        if (ChartWebViewBootstrap.IsNavigationFailure(e))
        {
            var dist = ChartHostDistLocator.Resolve(AppContext.BaseDirectory, _repoRoot);
            await ReportStartupFailureAsync(
                "Chart navigation failed",
                ChartWebViewBootstrap.DescribeNavigationFailure(e),
                dist.CheckedPaths).ConfigureAwait(true);
            return;
        }

        await InjectBridgeScriptAsync(_webView.CoreWebView2).ConfigureAwait(true);
    }

    private async Task NavigateShellAsync(WebView2 webView, Uri targetUri)
    {
        try
        {
            webView.Source = targetUri;
        }
        catch (Exception ex)
        {
            var dist = ChartHostDistLocator.Resolve(AppContext.BaseDirectory, _repoRoot);
            await ReportStartupFailureAsync("Navigation failed", ex.Message, dist.CheckedPaths).ConfigureAwait(true);
        }
    }

    private async Task ReportStartupFailureAsync(string title, string reason, IReadOnlyList<string> checkedPaths)
    {
        StatusText = reason;
        if (_webView is not null && _webView.CoreWebView2 is not null)
        {
            ChartWebViewBootstrap.ShowErrorPage(_webView, title, reason, checkedPaths, _repoRoot);
            IsStartupErrorOverlayVisible = false;
            return;
        }

        if (_webView is not null)
        {
            var init = await ChartWebViewBootstrap.EnsureCoreWebView2Async(_webView).ConfigureAwait(true);
            if (init.Success && _webView.CoreWebView2 is not null)
            {
                ChartWebViewBootstrap.ShowErrorPage(_webView, title, reason, checkedPaths, _repoRoot);
                IsStartupErrorOverlayVisible = false;
                return;
            }
        }

        ShowWpfStartupError(title, reason, checkedPaths);
    }

    private void ShowWpfStartupError(string title, string reason, IReadOnlyList<string> checkedPaths)
    {
        var recovery = ChartHostStartupErrorPage.RecoveryCommandForRepoRoot(_repoRoot);
        var details = $"{reason}{Environment.NewLine}{Environment.NewLine}Checked paths:{Environment.NewLine}"
                      + string.Join(Environment.NewLine, checkedPaths.Select(p => $"  {p}"))
                      + $"{Environment.NewLine}{Environment.NewLine}Recovery:{Environment.NewLine}  {recovery}";
        StartupErrorTitle = title;
        StartupErrorDetails = details;
        IsStartupErrorOverlayVisible = true;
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
        if (_webView?.CoreWebView2 is not null)
        {
            _webView.CoreWebView2.NavigationCompleted -= OnShellNavigationCompleted;
        }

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