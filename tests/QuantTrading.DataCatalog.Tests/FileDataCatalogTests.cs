namespace QuantTrading.DataCatalog.Tests;

using QuantTrading.DataCatalog;
using QuantTrading.Domain;

public sealed class FileDataCatalogTests
{
    [Fact]
    public async Task FileDataCatalog_import_and_read_bars_round_trip()
    {
        var root = Path.Combine(Path.GetTempPath(), "qt-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var importFile = Path.Combine(root, "import.csv");
            await File.WriteAllLinesAsync(importFile,
            [
                "start_ns,end_ns,open,high,low,close,volume,source",
                "100,200,10,12,9,11,3,test",
            ]);

            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = FindRepoInstrumentsConfig(),
            });

            var instrument = new InstrumentId("TX");
            var barType = new BarType("1m");
            await catalog.ImportBarsAsync(
                new BarImportRequest
                {
                    InstrumentId = instrument,
                    BarType = barType,
                    SourceFilePath = importFile,
                    TimestampConvention = "start",
                },
                CancellationToken.None);

            var bars = new List<Bar>();
            await foreach (var bar in catalog.ReadBarsAsync(
                new BarQuery
                {
                    InstrumentId = instrument,
                    BarType = barType,
                    StartInclusive = new UtcNanoseconds(0),
                    EndExclusive = new UtcNanoseconds(1_000),
                },
                CancellationToken.None))
            {
                bars.Add(bar);
            }

            Assert.Single(bars);
            Assert.Equal(11, bars[0].Close.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FileDataCatalog_loads_instruments_from_config()
    {
        var catalog = new ParquetDataCatalog(new DataCatalogOptions
        {
            RootDirectory = Path.GetTempPath(),
            InstrumentsConfigPath = FindRepoInstrumentsConfig(),
        });

        var instruments = await catalog.GetInstrumentsAsync(
            new InstrumentQuery { IsTradable = false },
            CancellationToken.None);
        Assert.Contains(instruments, i => i.Id.Value == "TX");
    }

    private static string FindRepoInstrumentsConfig()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir, "docs", "config", "instruments.taifex.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException("Could not locate docs/config/instruments.taifex.json");
    }
}