namespace QuantTrading.Desktop.ChartsHost;

using System.IO;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Creates a <see cref="CoreWebView2Environment"/> with a writable user-data folder.
/// </summary>
public static class ChartWebViewEnvironmentFactory
{
    public static async Task<CoreWebView2Environment> CreateAsync()
    {
        var userDataFolder = WebView2UserDataFolder.Resolve();
        Directory.CreateDirectory(userDataFolder);
        return await CoreWebView2Environment.CreateAsync(null, userDataFolder).ConfigureAwait(false);
    }
}