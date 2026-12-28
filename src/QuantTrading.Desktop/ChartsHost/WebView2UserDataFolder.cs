namespace QuantTrading.Desktop.ChartsHost;

using System.IO;

/// <summary>
/// Resolves a writable WebView2 user-data directory under LocalApplicationData.
/// </summary>
public static class WebView2UserDataFolder
{
    public const string AppFolderName = "OwlTrader";
    public const string WebView2Subfolder = "WebView2";

    public static string Resolve()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        return Path.Combine(localAppData, AppFolderName, WebView2Subfolder);
    }
}