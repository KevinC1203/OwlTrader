namespace QuantTrading.Application;

using System.Text.Json;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Import;
using QuantTrading.Domain;

public sealed class CatalogImportApplicationService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly ParquetDataCatalog _catalog;
    private readonly DataCatalogOptions _options;

    public CatalogImportApplicationService(DataCatalogOptions options)
    {
        _options = options;
        _catalog = new ParquetDataCatalog(options);
    }

    public CatalogImportApplicationService(ParquetDataCatalog catalog, DataCatalogOptions options)
    {
        _catalog = catalog;
        _options = options;
    }

    public DataCatalogOptions Options => _options;

    public Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(CancellationToken cancellationToken) =>
        _catalog.GetInstrumentsAsync(new InstrumentQuery(), cancellationToken);

    public Task<IReadOnlyList<MarketDataImportProfile>> LoadImportProfilesAsync(string profilesDirectory) =>
        Task.FromResult(ImportProfileLoader.LoadAllFromDirectory(profilesDirectory));

    public async Task<CatalogImportResult> ImportAsync(
        CatalogImportRequest request,
        IProgress<CatalogImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new CatalogImportProgress("Parsing and validating source file..."));
        var result = await _catalog.ImportFromProfileAsync(request, cancellationToken).ConfigureAwait(false);
        progress?.Report(new CatalogImportProgress(
            result.Succeeded
                ? $"Import completed: {result.AcceptedRows} rows written."
                : $"Import finished without write: {result.RejectedRows} rejected rows, {result.ValidationReport.Issues.Count} issues."));
        return result;
    }

    public static DataCatalogOptions LoadCatalogOptions(string catalogConfigPath, string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogConfigPath);
        if (!File.Exists(catalogConfigPath))
        {
            throw new FileNotFoundException("Catalog config was not found.", catalogConfigPath);
        }

        var json = File.ReadAllText(catalogConfigPath);
        var doc = JsonSerializer.Deserialize<CatalogConfigDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid catalog config: {catalogConfigPath}");
        if (string.IsNullOrWhiteSpace(doc.RootDirectory) || string.IsNullOrWhiteSpace(doc.InstrumentsConfigPath))
        {
            throw new InvalidDataException("catalog.json requires rootDirectory and instrumentsConfigPath.");
        }

        return new DataCatalogOptions
        {
            RootDirectory = ResolvePath(doc.RootDirectory, repoRoot),
            InstrumentsConfigPath = ResolvePath(doc.InstrumentsConfigPath, repoRoot),
        };
    }

    public static string DefaultCatalogConfigPath(string repoRoot) =>
        Path.Combine(repoRoot, "docs", "config", "templates", "catalog.json");

    public static string DefaultImportProfilesDirectory(string repoRoot) =>
        Path.Combine(repoRoot, "docs", "config", "templates", "import-profiles");

    private static string ResolvePath(string path, string repoRoot) =>
        Path.IsPathRooted(path) ? path : Path.Combine(repoRoot, path);

    private sealed class CatalogConfigDto
    {
        public string? RootDirectory { get; init; }

        public string? InstrumentsConfigPath { get; init; }
    }
}

public sealed record CatalogImportProgress(string Message);