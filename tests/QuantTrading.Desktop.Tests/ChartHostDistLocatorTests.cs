using QuantTrading.Desktop.ChartsHost;

namespace QuantTrading.Desktop.Tests;

public sealed class ChartHostDistLocatorTests : IDisposable
{
    private readonly string _tempRoot;

    public ChartHostDistLocatorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "owltrader-desktop-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup for parallel test runs.
        }
    }

    [Fact]
    public void Resolve_WhenDistFolderMissing_IsInvalid()
    {
        var repoRoot = Path.Combine(_tempRoot, "repo");
        var baseDir = Path.Combine(_tempRoot, "out");
        Directory.CreateDirectory(repoRoot);
        Directory.CreateDirectory(baseDir);

        var result = ChartHostDistLocator.Resolve(baseDir, repoRoot);

        Assert.False(result.IsValid);
        Assert.Null(result.DistDirectory);
        Assert.Equal(2, result.CheckedPaths.Count);
    }

    [Fact]
    public void Resolve_WhenDistFolderExistsWithoutIndexHtml_IsInvalid()
    {
        var repoRoot = Path.Combine(_tempRoot, "repo");
        var baseDir = Path.Combine(_tempRoot, "out");
        Directory.CreateDirectory(Path.Combine(baseDir, "charts-host", "dist"));
        Directory.CreateDirectory(repoRoot);

        var result = ChartHostDistLocator.Resolve(baseDir, repoRoot);

        Assert.False(result.IsValid);
        Assert.Contains("index.html", result.MissingReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_WhenIndexHtmlUnderBaseDirectory_IsValid()
    {
        var repoRoot = Path.Combine(_tempRoot, "repo");
        var baseDir = Path.Combine(_tempRoot, "out");
        var dist = Path.Combine(baseDir, "charts-host", "dist");
        Directory.CreateDirectory(dist);
        Directory.CreateDirectory(repoRoot);
        File.WriteAllText(Path.Combine(dist, "index.html"), "<html></html>");

        var result = ChartHostDistLocator.Resolve(baseDir, repoRoot);

        Assert.True(result.IsValid);
        Assert.Equal(dist, result.DistDirectory);
        Assert.True(File.Exists(result.IndexHtmlPath));
    }

    [Fact]
    public void Resolve_WhenIndexHtmlOnlyUnderRepoFallback_IsValid()
    {
        var repoRoot = Path.Combine(_tempRoot, "repo");
        var baseDir = Path.Combine(_tempRoot, "out");
        var dist = Path.Combine(repoRoot, ChartHostDistLocator.RelativeDistFromRepo);
        Directory.CreateDirectory(dist);
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(dist, "index.html"), "<html></html>");

        var result = ChartHostDistLocator.Resolve(baseDir, repoRoot);

        Assert.True(result.IsValid);
        Assert.Equal(dist, result.DistDirectory);
    }
}