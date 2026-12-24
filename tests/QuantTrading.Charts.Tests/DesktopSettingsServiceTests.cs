using QuantTrading.Charts.Settings;

namespace QuantTrading.Charts.Tests;

public sealed class DesktopSettingsServiceTests
{
    [Fact]
    public void REQ000_InstrumentsOverlay_SeedsLocalCopyAndDoesNotWriteRepositoryFile()
    {
        var repoRoot = FindRepoRoot();
        var repoInstruments = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
        var original = File.ReadAllText(repoInstruments);
        var root = Path.Combine(Path.GetTempPath(), $"owl-settings-{Guid.NewGuid():N}");
        try
        {
            var layout = new DesktopConfigLayout(root, repoRoot);
            var settings = new DesktopSettingsService(layout);

            Assert.True(File.Exists(layout.InstrumentsOverlayPath));
            Assert.Equal(original, File.ReadAllText(layout.InstrumentsOverlayPath));
            Assert.False(layout.IsRepositoryInstrumentsPath(settings.ResolveInstrumentsPath()));

            var overlay = File.ReadAllText(layout.InstrumentsOverlayPath).Replace("\"TX\"", "\"TX\"", StringComparison.Ordinal);
            settings.WriteDocument("instruments", overlay);

            Assert.Equal(original, File.ReadAllText(repoInstruments));
            Assert.Throws<InvalidOperationException>(() =>
                settings.WriteDocument(
                    "catalog",
                    """
                    { "rootDirectory": "data/catalog", "instrumentsConfigPath": "docs/config/instruments.taifex.json" }
                    """));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            Assert.Equal(original, File.ReadAllText(repoInstruments));
        }
    }

    [Fact]
    public void REQ000_RiskLimits_SchemaFailureRefusesSave()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), $"owl-settings-{Guid.NewGuid():N}");
        try
        {
            var settings = new DesktopSettingsService(new DesktopConfigLayout(root, repoRoot));
            var invalid = """
                {
                  "version": "",
                  "maxNetPositionLots": 0,
                  "maxOrderLots": 0,
                  "maxDailyLossTwd": -1,
                  "staleQuoteSecondsDay": 0,
                  "staleQuoteSecondsNight": 0,
                  "orderRatePerSecond": 1,
                  "marginPollIntervalSeconds": 1,
                  "marginUtilizationMaxPct": 80,
                  "killSwitch": { "autoFlatten": false }
                }
                """;
            Assert.ThrowsAny<Exception>(() => settings.WriteDocument("risk", invalid));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void DesktopSettings_DefaultRoot_UsesLocalApplicationDataOwlTraderConfig()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OwlTrader",
            "config");
        Assert.Equal(expected, DesktopConfigLayout.DefaultRootDirectory());
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "QuantTrading.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
