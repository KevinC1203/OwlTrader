namespace QuantTrading.DataCatalog.Tests;

using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class ParquetDataCatalogTests
{
    [Fact]
    public async Task TESTPLAN_MVP02_parquet_readback_matches_import()
    {
        var root = CreateTempRoot();
        try
        {
            var repoRoot = FindRepoRoot();
            var profilePath = Path.Combine(repoRoot, "docs", "config", "templates", "import-profiles", "bar-1m-start-ns.csv.json");
            var sourcePath = Path.Combine(repoRoot, "docs", "config", "samples", "catalog-import", "sample-bars-1m.csv");
            var catalog = CreateCatalog(root, repoRoot);
            var instrument = new InstrumentId("TX");
            var barType = new BarType("1m");

            var importResult = await catalog.ImportFromProfileAsync(
                new CatalogImportRequest
                {
                    ProfilePath = profilePath,
                    SourceFilePath = sourcePath,
                    InstrumentId = instrument,
                },
                CancellationToken.None);

            Assert.True(importResult.Succeeded);
            Assert.Equal(2, importResult.AcceptedRows);
            Assert.NotNull(importResult.OutputParquetPath);
            Assert.True(File.Exists(importResult.OutputParquetPath));

            var bars = new List<Bar>();
            await foreach (var bar in catalog.ReadBarsAsync(
                new BarQuery
                {
                    InstrumentId = instrument,
                    BarType = barType,
                    StartInclusive = new UtcNanoseconds(0),
                    EndExclusive = new UtcNanoseconds(long.MaxValue / 2),
                },
                CancellationToken.None))
            {
                bars.Add(bar);
            }

            Assert.Equal(2, bars.Count);
            Assert.Equal(11, bars[0].Close.Value);
            Assert.Equal(12, bars[1].Close.Value);
            Assert.Equal(1_060_000_000_000L, bars[1].StartTimestamp.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TESTPLAN_MVP01_import_reports_malformed_rows()
    {
        var root = CreateTempRoot();
        try
        {
            var repoRoot = FindRepoRoot();
            var profilePath = Path.Combine(repoRoot, "docs", "config", "templates", "import-profiles", "bar-1m-start-ns.csv.json");
            var sourcePath = Path.Combine(root, "bad.csv");
            await File.WriteAllLinesAsync(sourcePath,
            [
                "start_ns,open,high,low,close,volume",
                "100,10,12,9,11,3",
                "200,not-a-decimal,12,9,11,3",
            ]);

            var catalog = CreateCatalog(root, repoRoot);
            var result = await catalog.ImportFromProfileAsync(
                new CatalogImportRequest
                {
                    ProfilePath = profilePath,
                    SourceFilePath = sourcePath,
                    InstrumentId = new InstrumentId("TX"),
                },
                CancellationToken.None);

            Assert.True(result.Succeeded);
            Assert.Equal(1, result.AcceptedRows);
            Assert.Equal(1, result.RejectedRows);
            Assert.Contains(result.ValidationReport.Issues, i => i.Code == "ERR_BAD_DECIMAL");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task REQ001_tick_import_preserves_decimal_fields_round_trip()
    {
        var root = CreateTempRoot();
        try
        {
            var repoRoot = FindRepoRoot();
            var profilePath = Path.Combine(repoRoot, "docs", "config", "templates", "import-profiles", "tick-unix-ns.csv.json");
            var sourcePath = Path.Combine(repoRoot, "docs", "config", "samples", "catalog-import", "sample-ticks.csv");
            var catalog = CreateCatalog(root, repoRoot);
            var instrument = new InstrumentId("TX");

            var importResult = await catalog.ImportFromProfileAsync(
                new CatalogImportRequest
                {
                    ProfilePath = profilePath,
                    SourceFilePath = sourcePath,
                    InstrumentId = instrument,
                },
                CancellationToken.None);

            Assert.True(importResult.Succeeded);

            var ticks = new List<TradeTick>();
            await foreach (var tick in catalog.ReadTradesAsync(
                new TradeQuery
                {
                    InstrumentId = instrument,
                    StartInclusive = new UtcNanoseconds(0),
                    EndExclusive = new UtcNanoseconds(10_000),
                },
                CancellationToken.None))
            {
                ticks.Add(tick);
            }

            Assert.Equal(2, ticks.Count);
            Assert.Equal(17500m, ticks[0].Price.Value);
            Assert.Equal(2m, ticks[0].Quantity.Value);
            Assert.Equal(17501m, ticks[1].Price.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ParquetDataCatalog CreateCatalog(string root, string repoRoot) =>
        new(new DataCatalogOptions
        {
            RootDirectory = root,
            InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
        });

    private static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "qt-parquet-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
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