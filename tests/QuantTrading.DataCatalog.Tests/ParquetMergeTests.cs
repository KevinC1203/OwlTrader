using QuantTrading.DataCatalog;
using QuantTrading.Domain;

namespace QuantTrading.DataCatalog.Tests;

public sealed class ParquetMergeTests
{
    [Fact]
    public async Task REQ_Parity_AC10_ConcurrentMergeBars_SameParquetPath_DoesNotThrow()
    {
        var root = Path.Combine(Path.GetTempPath(), "qt-merge-par-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var repoRoot = FindRepoRoot();
            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            });
            var instrument = new InstrumentId("MXFA7");
            var barType = new BarType("1m");
            var tasks = Enumerable.Range(0, 24).Select(i =>
                catalog.MergeBarsAsync(
                    [BarAt(instrument, (1_000_000_000_000L + i) * 1_000_000L, 10m + i)],
                    instrument,
                    barType,
                    $"batch-{i}",
                    CancellationToken.None));
            await Task.WhenAll(tasks);

            var bars = await catalog.ReadAllBarsAsync(instrument, barType, CancellationToken.None);
            Assert.Equal(24, bars.Count);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task REQ012_AC03_MergeBars_KeepsPreviousRange()
    {
        var root = Path.Combine(Path.GetTempPath(), "qt-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var repoRoot = FindRepoRoot();
            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json"),
            });
            var instrument = new InstrumentId("TXFA6");
            var barType = new BarType("1m");
            await catalog.MergeBarsAsync(
                [BarAt(instrument, 1_000_000_000_000L, 10m)],
                instrument,
                barType,
                "first",
                CancellationToken.None);
            await catalog.MergeBarsAsync(
                [BarAt(instrument, 2_000_000_000_000L, 11m)],
                instrument,
                barType,
                "second",
                CancellationToken.None);

            var bars = await catalog.ReadAllBarsAsync(instrument, barType, CancellationToken.None);
            Assert.Equal(2, bars.Count);
            Assert.Equal(10m, bars[0].Close.Value);
            Assert.Equal(11m, bars[1].Close.Value);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Bar BarAt(InstrumentId instrument, long startNs, decimal close) =>
        new()
        {
            InstrumentId = instrument,
            BarType = new BarType("1m"),
            Open = new Price(close),
            High = new Price(close),
            Low = new Price(close),
            Close = new Price(close),
            Volume = new Quantity(1m),
            StartTimestamp = new UtcNanoseconds(startNs),
            EndTimestamp = new UtcNanoseconds(startNs + 60_000_000_000L),
            IsClosed = true,
            Source = "test",
        };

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
