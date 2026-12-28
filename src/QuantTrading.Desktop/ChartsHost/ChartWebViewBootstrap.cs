namespace QuantTrading.Desktop.ChartsHost;

using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

/// <summary>
/// WebView2 initialization and error-page navigation for the desktop chart shell.
/// </summary>
public static class ChartWebViewBootstrap
{
    public sealed record InitResult(bool Success, string? ErrorMessage);

    public static async Task<InitResult> EnsureCoreWebView2Async(WebView2 webView)
    {
        ArgumentNullException.ThrowIfNull(webView);

        if (webView.CoreWebView2 is not null)
        {
            return new InitResult(true, null);
        }

        CoreWebView2Environment environment;
        try
        {
            environment = await ChartWebViewEnvironmentFactory.CreateAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            return new InitResult(false, $"Failed to create WebView2 environment: {ex.Message}");
        }

        string? initError = null;
        void OnInitializationCompleted(object? sender, CoreWebView2InitializationCompletedEventArgs e)
        {
            if (!e.IsSuccess)
            {
                initError = e.InitializationException?.Message
                            ?? "WebView2 initialization failed (unknown error).";
            }
        }

        webView.CoreWebView2InitializationCompleted += OnInitializationCompleted;
        try
        {
            await webView.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            return new InitResult(false, ex.Message);
        }
        finally
        {
            webView.CoreWebView2InitializationCompleted -= OnInitializationCompleted;
        }

        if (initError is not null)
        {
            return new InitResult(false, initError);
        }

        return webView.CoreWebView2 is null
            ? new InitResult(false, "WebView2 core is null after initialization.")
            : new InitResult(true, null);
    }

    public static void ShowErrorPage(
        WebView2 webView,
        string title,
        string reason,
        IEnumerable<string> checkedPaths,
        string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(webView);
        var html = ChartHostStartupErrorPage.BuildHtml(
            title,
            reason,
            checkedPaths,
            ChartHostStartupErrorPage.RecoveryCommandForRepoRoot(repoRoot));
        webView.NavigateToString(html);
    }

    public static bool IsNavigationFailure(CoreWebView2NavigationCompletedEventArgs e) =>
        !e.IsSuccess || (e.HttpStatusCode >= 400 && e.HttpStatusCode is not 0);

    public static string DescribeNavigationFailure(CoreWebView2NavigationCompletedEventArgs e) =>
        $"Navigation failed: {e.WebErrorStatus}, HTTP {e.HttpStatusCode}";
}