namespace QuantTrading.Desktop.ChartsHost;

using System.IO;

/// <summary>
/// Resolves the charts-host <c>dist</c> folder and validates that <c>index.html</c> exists.
/// </summary>
public static class ChartHostDistLocator
{
    public static readonly string RelativeDistFromRepo = Path.Combine(
        "src",
        "QuantTrading.Desktop",
        "charts-host",
        "dist");

    public static ChartHostDistResolution Resolve(string appBaseDirectory, string repoRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(appBaseDirectory);
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);

        var checkedPaths = new List<string>();
        var candidates = new[]
        {
            Path.Combine(appBaseDirectory, "charts-host", "dist"),
            Path.Combine(repoRoot, RelativeDistFromRepo),
        };

        foreach (var dir in candidates)
        {
            checkedPaths.Add(dir);
            var indexPath = Path.Combine(dir, "index.html");
            if (File.Exists(indexPath))
            {
                return new ChartHostDistResolution(dir, indexPath, checkedPaths, IsValid: true, MissingReason: null);
            }
        }

        var reason = "charts-host dist/index.html was not found at any checked location.";
        return new ChartHostDistResolution(null, null, checkedPaths, IsValid: false, MissingReason: reason);
    }
}

public sealed record ChartHostDistResolution(
    string? DistDirectory,
    string? IndexHtmlPath,
    IReadOnlyList<string> CheckedPaths,
    bool IsValid,
    string? MissingReason);