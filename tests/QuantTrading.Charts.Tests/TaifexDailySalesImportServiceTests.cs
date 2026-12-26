using System.IO.Compression;
using System.Text;
using QuantTrading.Application;
using QuantTrading.Application.Taifex;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataCatalog.Taifex;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Charts.Tests;

public sealed class TaifexDailySalesImportServiceTests
{
    [Fact]
    public async Task REQ_SymbolSettings_AC32_LocalZip_ImportsTicksAndBars()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), "owl-taifex-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var catalogRoot = Path.Combine(root, "catalog");
        Directory.CreateDirectory(catalogRoot);
        var localFolder = Path.Combine(root, "downloads");
        Directory.CreateDirectory(localFolder);

        var rpt = """
            20251226,TX,202601,084501,21000,2,0,0,N
            20251226,TX,202601,084502,21001,4,0,0,N
            """;
        var zipPath = Path.Combine(localFolder, "Daily_2025_12_26.zip");
        await WriteZipWithRptAsync(zipPath, rpt);

        var options = new DataCatalogOptions
        {
            RootDirectory = catalogRoot,
            InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
        };
        var catalog = new ParquetDataCatalog(options);
        var localCatalog = new LocalInstrumentCatalogStore(Path.Combine(root, "instruments.catalog.json"));
        var lookup = TaifexMarketDataSpecLookup.Load(options.InstrumentsConfigPath);
        var importer = new TaifexDailySalesImportService(catalog, localCatalog, lookup);

        var summary = await importer.ImportAsync(
            new TaifexDailySalesImportRequest
            {
                LocalFolderPath = localFolder,
                RedownloadExisting = true,
                ProductFilter = "TX",
            },
            CancellationToken.None);

        Assert.True(summary.Succeeded);
        Assert.True(summary.TicksStored >= 2);
        Assert.True(summary.BarsStored >= 1);
        Assert.Contains("TX-202601", summary.StoredInstrumentIds, StringComparer.OrdinalIgnoreCase);

        var ticks = await catalog.ReadAllTicksAsync(
            new InstrumentId("TX-202601"),
            CancellationToken.None,
            CatalogDataSourceIds.Taifex);
        Assert.True(ticks.Count >= 2);
        var bars = await catalog.ReadAllBarsAsync(
            new InstrumentId("TX-202601"),
            new BarType("1m"),
            CancellationToken.None,
            CatalogDataSourceIds.Taifex);
        Assert.NotEmpty(bars);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC42_LocalZipWithCsv_ImportsTicksAndBars()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), "owl-taifex-csv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var catalogRoot = Path.Combine(root, "catalog");
        Directory.CreateDirectory(catalogRoot);
        var localFolder = Path.Combine(root, "downloads");
        Directory.CreateDirectory(localFolder);

        var body = "20251226,MTX,202601,084501,21000,2,0,0,N\n";
        await WriteZipWithEntryAsync(
            Path.Combine(localFolder, "Daily_2025_12_26.zip"),
            "Daily_2025_12_26.csv",
            body);

        var options = new DataCatalogOptions
        {
            RootDirectory = catalogRoot,
            InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
        };
        var catalog = new ParquetDataCatalog(options);
        var localCatalog = new LocalInstrumentCatalogStore(Path.Combine(root, "instruments.catalog.json"));
        var lookup = TaifexMarketDataSpecLookup.Load(options.InstrumentsConfigPath);
        var importer = new TaifexDailySalesImportService(catalog, localCatalog, lookup);

        var summary = await importer.ImportAsync(
            new TaifexDailySalesImportRequest
            {
                LocalFolderPath = localFolder,
                RedownloadExisting = true,
                ProductFilter = "MTX",
            },
            CancellationToken.None);

        Assert.True(summary.Succeeded);
        Assert.Contains("讀取", summary.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("下載 0 日", summary.Message, StringComparison.Ordinal);
        Assert.Contains("MTX-202601", summary.StoredInstrumentIds, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC33_Import_SkipsExistingTradingDayUnlessRedownload()
    {
        var repoRoot = FindRepoRoot();
        var root = Path.Combine(Path.GetTempPath(), "owl-taifex-skip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var catalogRoot = Path.Combine(root, "catalog");
        var localFolder = Path.Combine(root, "downloads");
        Directory.CreateDirectory(localFolder);
        await WriteZipWithRptAsync(
            Path.Combine(localFolder, "Daily_2025_12_26.zip"),
            "20251226,TX,202601,084501,21000,2,0,0,N\n");

        var options = new DataCatalogOptions
        {
            RootDirectory = catalogRoot,
            InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
        };
        var catalog = new ParquetDataCatalog(options);
        var localCatalog = new LocalInstrumentCatalogStore(Path.Combine(root, "instruments.catalog.json"));
        var lookup = TaifexMarketDataSpecLookup.Load(options.InstrumentsConfigPath);
        var importer = new TaifexDailySalesImportService(catalog, localCatalog, lookup);

        var first = await importer.ImportAsync(
            new TaifexDailySalesImportRequest { LocalFolderPath = localFolder, RedownloadExisting = true },
            CancellationToken.None);
        Assert.True(first.TradesParsed > 0);

        var second = await importer.ImportAsync(
            new TaifexDailySalesImportRequest { LocalFolderPath = localFolder, RedownloadExisting = false },
            CancellationToken.None);
        Assert.True(second.DatesSkippedExisting >= 1);
        Assert.Equal(0, second.TradesParsed);
    }

    private static async Task WriteZipWithRptAsync(string zipPath, string rptBody) =>
        await WriteZipWithEntryAsync(zipPath, "Daily_2025_12_26.rpt", rptBody);

    private static async Task WriteZipWithEntryAsync(string zipPath, string entryName, string body)
    {
        TaifexEncoding.EnsureRegistered();
        var bytes = Encoding.GetEncoding(950).GetBytes(body);
        await using var fs = File.Create(zipPath);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        await using var entryStream = entry.Open();
        await entryStream.WriteAsync(bytes);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "QuantTrading.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}