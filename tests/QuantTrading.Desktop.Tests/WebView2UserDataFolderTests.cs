using QuantTrading.Desktop.ChartsHost;

namespace QuantTrading.Desktop.Tests;

public sealed class WebView2UserDataFolderTests
{
    [Fact]
    public void Resolve_ReturnsPathUnderOwlTraderWebView2()
    {
        var path = WebView2UserDataFolder.Resolve();

        Assert.False(string.IsNullOrWhiteSpace(path));
        Assert.Contains(WebView2UserDataFolder.AppFolderName, path, StringComparison.Ordinal);
        Assert.Contains(WebView2UserDataFolder.WebView2Subfolder, path, StringComparison.Ordinal);
        Assert.DoesNotContain("..", path, StringComparison.Ordinal);
    }
}