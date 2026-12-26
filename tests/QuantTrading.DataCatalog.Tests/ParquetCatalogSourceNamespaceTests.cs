namespace QuantTrading.DataCatalog.Tests;

using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public sealed class ParquetCatalogSourceNamespaceTests
{
    [Fact]
    public async Task REQ_QuoteManager_AC01_NamespacedWrites_DoNotCollideAcrossSources()
    {
        var root = CreateTempRoot();
        try
        {
            var catalog = CreateCatalog(root);
            var ts = new UtcNanoseconds(1_700_000_000_000_000_000L);
            var taifexBar = MakeBar("MTX-202701", ts, 100m);
            var fubonBar = MakeBar("MXFA7", ts, 200m);

            await catalog.MergeBarsAsync(
                [taifexBar],
                new InstrumentId("MTX-202701"),
                new BarType("1m"),
                "test",
                CancellationToken.None,
                CatalogDataSourceIds.Taifex);
            await catalog.MergeBarsAsync(
                [fubonBar],
                new InstrumentId("MXFA7"),
                new BarType("1m"),
                "test",
                CancellationToken.None,
                CatalogDataSourceIds.Fubon);

            var taifexRead = await ReadOne(
                catalog,
                "MTX-202701",
                CatalogDataSourceIds.Taifex,
                CancellationToken.None);
            var fubonRead = await ReadOne(
                catalog,
                "MXFA7",
                CatalogDataSourceIds.Fubon,
                CancellationToken.None);

            Assert.Equal(100m, taifexRead.Close.Value);
            Assert.Equal(200m, fubonRead.Close.Value);
            Assert.True(File.Exists(Path.Combine(root, "bars", "taifex", "MTX-202701", "1m", "data.parquet")));
            Assert.True(File.Exists(Path.Combine(root, "bars", "fubon", "MXFA7", "1m", "data.parquet")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task REQ_QuoteManager_AC02_LegacyFlat_ReadFallback_WhenNamespacedMissing()
    {
        var root = CreateTempRoot();
        try
        {
            var catalog = CreateCatalog(root);
            var ts = new UtcNanoseconds(1_700_000_000_000_000_000L);
            var legacyBar = MakeBar("TX", ts, 42m);
            await catalog.MergeBarsAsync(
                [legacyBar],
                new InstrumentId("TX"),
                new BarType("1m"),
                "legacy",
                CancellationToken.None);

            var withTaifexSource = await ReadOne(
                catalog,
                "TX",
                CatalogDataSourceIds.Taifex,
                CancellationToken.None);
            Assert.Equal(42m, withTaifexSource.Close.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void REQ_QuoteManager_AC03_Discovery_ReportsSourceAndCode()
    {
        var root = CreateTempRoot();
        try
        {
            var catalog = CreateCatalog(root);
            Directory.CreateDirectory(Path.Combine(root, "bars", "custom", "MY_TXF", "1m"));
            File.WriteAllText(Path.Combine(root, "bars", "custom", "MY_TXF", "1m", "data.parquet"), string.Empty);
            _ = catalog;

            var discovered = CatalogSymbolDiscovery.Discover(root);
            Assert.Contains(
                discovered,
                d => string.Equals(d.StorageSourceId, CatalogDataSourceIds.Custom, StringComparison.Ordinal)
                    && string.Equals(d.InstrumentId, "MY_TXF", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<Bar> ReadOne(
        ParquetDataCatalog catalog,
        string code,
        string? sourceId,
        CancellationToken cancellationToken)
    {
        var bars = await catalog.ReadAllBarsAsync(
            new InstrumentId(code),
            new BarType("1m"),
            cancellationToken,
            sourceId);
        Assert.Single(bars);
        return bars[0];
    }

    private static Bar MakeBar(string code, UtcNanoseconds end, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId(code),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(end.Value - 60_000_000_000L),
            EndTimestamp = end,
            Open = new Price(close - 1),
            High = new Price(close + 1),
            Low = new Price(close - 2),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = "test",
        };

    private static string CreateTempRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "owl-ns-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static ParquetDataCatalog CreateCatalog(string root) =>
        new(new DataCatalogOptions
        {
            RootDirectory = root,
            InstrumentsConfigPath = Path.Combine(FindRepoRoot(), "docs", "config", "instruments.taifex.json"),
        });

    [Fact]
    public async Task REQ_QuoteManager_AC08_NamespacedCsvImport_MergesWithoutWipingExisting()
    {
        var root = CreateTempRoot();
        try
        {
            var repoRoot = FindRepoRoot();
            var profilePath = Path.Combine(
                repoRoot,
                "docs",
                "config",
                "templates",
                "import-profiles",
                "bar-1m-start-ns.csv.json");
            var catalog = CreateCatalog(root);
            var existing = MakeBar("MXFA7", new UtcNanoseconds(1_000_000_000_000L), 50m);
            await catalog.MergeBarsAsync(
                [existing],
                new InstrumentId("MXFA7"),
                new BarType("1m"),
                "seed",
                CancellationToken.None,
                CatalogDataSourceIds.Fubon);

            var csvPath = Path.Combine(root, "import-one.csv");
            await File.WriteAllLinesAsync(csvPath,
            [
                "start_ns,open,high,low,close,volume",
                "2000000000000,300,301,299,300,1",
            ]);

            var result = await catalog.ImportFromProfileAsync(
                new CatalogImportRequest
                {
                    ProfilePath = profilePath,
                    SourceFilePath = csvPath,
                    InstrumentId = new InstrumentId("MXFA7"),
                    StorageSourceId = CatalogDataSourceIds.Fubon,
                    StorageSymbolCode = "MXFA7",
                },
                CancellationToken.None);

            Assert.True(result.Succeeded);
            var bars = await catalog.ReadAllBarsAsync(
                new InstrumentId("MXFA7"),
                new BarType("1m"),
                CancellationToken.None,
                CatalogDataSourceIds.Fubon);
            Assert.Equal(2, bars.Count);
            Assert.Contains(bars, b => b.Close.Value == 50m);
            Assert.Contains(bars, b => b.Close.Value == 300m);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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