namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using System.Text.Json.Nodes;

public sealed class DesktopConfigLayout
{
    public const string InstrumentsFileName = "instruments.taifex.json";

    public DesktopConfigLayout(string rootDirectory, string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        RootDirectory = Path.GetFullPath(rootDirectory);
        RepoRoot = Path.GetFullPath(repoRoot);
    }

    public string RootDirectory { get; }

    public string RepoRoot { get; }

    public string BrokersPath => Path.Combine(RootDirectory, "brokers.json");

    public string AccountsPath => Path.Combine(RootDirectory, "accounts.json");

    public string RuntimePath => Path.Combine(RootDirectory, "runtime.json");

    public string CatalogPath => Path.Combine(RootDirectory, "catalog.json");

    public string RiskLimitsPath => Path.Combine(RootDirectory, "risk.limits.json");

    public string ReconciliationPath => Path.Combine(RootDirectory, "execution-reconciliation.json");

    public string InstrumentsOverlayPath => Path.Combine(RootDirectory, InstrumentsFileName);

    public string InstrumentsCatalogPath => Path.Combine(RootDirectory, "instruments.catalog.json");

    public string BacktestProfilePath => Path.Combine(RootDirectory, "backtest.profile.json");

    public string ChartStrategiesPath => Path.Combine(RootDirectory, "chart.strategies.json");

    public string ChartOptimizerPresetsPath => Path.Combine(RootDirectory, "chart.strategy-optimizer-presets.json");

    public string BrokerProfilesPath => Path.Combine(RootDirectory, "broker-profiles.json");

    public string SymbolMappingsPath => Path.Combine(RootDirectory, "symbol-mappings.json");

    public string HolidayCalendarPath => Path.Combine(RepoRoot, "docs", "config", "taifex-holidays-2026.json");

    public string RepoInstrumentsPath => Path.Combine(RepoRoot, "docs", "config", InstrumentsFileName);

    public string JournalDirectory => Path.Combine(RootDirectory, "journal");

    public static string DefaultRootDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OwlTrader",
            "config");

    public string ResolveDocumentPath(string document) => document switch
    {
        "brokers" => BrokersPath,
        "accounts" => AccountsPath,
        "runtime" => RuntimePath,
        "catalog" => CatalogPath,
        "risk" => RiskLimitsPath,
        "reconciliation" => ReconciliationPath,
        "instruments" => InstrumentsOverlayPath,
        "backtest.profile" => BacktestProfilePath,
        "chart.strategies" => ChartStrategiesPath,
        "chart.strategy-optimizer-presets" => ChartOptimizerPresetsPath,
        _ => throw new ArgumentOutOfRangeException(nameof(document), document, "Unknown settings document."),
    };

    public void SeedFromRepositoryIfMissing()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(JournalDirectory);
        CopyIfMissing(Path.Combine(RepoRoot, "docs", "config", "templates", "brokers.json"), BrokersPath);
        CopyIfMissing(Path.Combine(RepoRoot, "docs", "config", "templates", "accounts.json"), AccountsPath);
        CopyIfMissing(Path.Combine(RepoRoot, "docs", "config", "templates", "runtime.json"), RuntimePath);
        CopyIfMissing(Path.Combine(RepoRoot, "docs", "config", "templates", "catalog.json"), CatalogPath);
        CopyIfMissing(Path.Combine(RepoRoot, "docs", "config", "risk.limits.paper.example.json"), RiskLimitsPath);
        CopyIfMissing(
            Path.Combine(RepoRoot, "docs", "config", "templates", "execution-reconciliation.json"),
            ReconciliationPath);
        CopyIfMissing(RepoInstrumentsPath, InstrumentsOverlayPath);
        if (!File.Exists(BacktestProfilePath))
        {
            File.WriteAllText(BacktestProfilePath, DefaultBacktestProfileJson);
        }

        if (!File.Exists(ChartStrategiesPath))
        {
            File.WriteAllText(ChartStrategiesPath, DefaultChartStrategiesJson);
        }

        PointCatalogAtOverlay();
    }

    public void ImportInstrumentsTemplate()
    {
        if (!File.Exists(RepoInstrumentsPath))
        {
            throw new FileNotFoundException("Repository instruments template was not found.", RepoInstrumentsPath);
        }

        Directory.CreateDirectory(RootDirectory);
        File.Copy(RepoInstrumentsPath, InstrumentsOverlayPath, overwrite: true);
    }

    public bool IsRepositoryInstrumentsPath(string path)
    {
        var full = Path.GetFullPath(path);
        return string.Equals(full, Path.GetFullPath(RepoInstrumentsPath), StringComparison.OrdinalIgnoreCase);
    }

    private void PointCatalogAtOverlay()
    {
        if (!File.Exists(CatalogPath))
        {
            return;
        }

        var node = JsonNode.Parse(File.ReadAllText(CatalogPath)) as JsonObject
            ?? throw new InvalidDataException("catalog.json must be a JSON object.");
        var current = node["instrumentsConfigPath"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(current)
            || current.Replace('\\', '/').EndsWith("docs/config/instruments.taifex.json", StringComparison.OrdinalIgnoreCase)
            || IsRepositoryInstrumentsPath(ResolveMaybeRelative(current)))
        {
            node["instrumentsConfigPath"] = InstrumentsOverlayPath;
            File.WriteAllText(CatalogPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private string ResolveMaybeRelative(string path) =>
        Path.IsPathRooted(path) ? path : Path.Combine(RepoRoot, path);

    private static void CopyIfMissing(string source, string destination)
    {
        if (File.Exists(destination))
        {
            return;
        }

        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Required settings template was not found.", source);
        }

        File.Copy(source, destination);
    }

    private const string DefaultBacktestProfileJson =
        """
        {
          "strategyId": "limit-on-first-trade",
          "strategyParameters": { "limit": "20000" },
          "instruments": [ "TX" ],
          "barTypes": [ "1m" ],
          "startDateTaipei": "",
          "endDateTaipei": "",
          "initialCapital": "1000000",
          "accountCurrency": "TWD",
          "feeModelConfiguration": "fees=0",
          "slippageModelConfiguration": "slippage=0",
          "fillModelConfiguration": "slippage=1",
          "dataManifestVersion": "mvp",
          "randomSeed": null
        }
        """;

    private const string DefaultChartStrategiesJson =
        """
        {
          "version": 1,
          "selectedEntryId": null,
          "entries": []
        }
        """;
}
