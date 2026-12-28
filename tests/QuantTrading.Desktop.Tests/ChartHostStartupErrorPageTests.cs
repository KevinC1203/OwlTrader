using QuantTrading.Desktop.ChartsHost;

namespace QuantTrading.Desktop.Tests;

public sealed class ChartHostStartupErrorPageTests
{
    [Fact]
    public void BuildHtml_IncludesReasonPathsAndRecovery()
    {
        var html = ChartHostStartupErrorPage.BuildHtml(
            "Test title",
            "Something failed",
            new[] { @"C:\app\charts-host\dist", @"C:\repo\src\QuantTrading.Desktop\charts-host\dist" },
            "npm ci && npm run build");

        Assert.Contains("Test title", html, StringComparison.Ordinal);
        Assert.Contains("Something failed", html, StringComparison.Ordinal);
        Assert.Contains(@"C:\app\charts-host\dist", html, StringComparison.Ordinal);
        Assert.Contains("npm ci", html, StringComparison.Ordinal);
        Assert.Contains("<!DOCTYPE html>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RecoveryCommandForRepoRoot_PointsAtChartsHostFolder()
    {
        var cmd = ChartHostStartupErrorPage.RecoveryCommandForRepoRoot(@"D:\OwlTrader");
        Assert.Contains("QuantTrading.Desktop", cmd, StringComparison.Ordinal);
        Assert.Contains("charts-host", cmd, StringComparison.Ordinal);
        Assert.Contains(ChartHostStartupErrorPage.DefaultRecoveryCommand, cmd, StringComparison.Ordinal);
    }
}