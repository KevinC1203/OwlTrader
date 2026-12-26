namespace QuantTrading.DataCatalog.Tests;

using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public sealed class ParquetCatalogManifestConcurrencyTests
{
    [Fact]
    public async Task REQ_Parity_AC07_ConcurrentManifestUpserts_DoNotThrow()
    {
        var root = Path.Combine(Path.GetTempPath(), "owl-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            var instruments = Path.Combine(repoRoot, "config", "instruments.taifex.json");
            if (!File.Exists(instruments))
            {
                instruments = Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
            }

            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = instruments,
            });
            var ts = new UtcNanoseconds(1_700_000_000_000_000_000L);
            var tasks = Enumerable.Range(0, 32).Select(i =>
                catalog.MergeBarsAsync(
                    [MakeBar($"SYM{i}", ts, i)],
                    new InstrumentId($"SYM{i}"),
                    new BarType("1m"),
                    "concurrent-test",
                    CancellationToken.None,
                    CatalogDataSourceIds.Custom));
            await Task.WhenAll(tasks);
            Assert.True(File.Exists(Path.Combine(root, "catalog.manifest.json")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static Bar MakeBar(string instrumentId, UtcNanoseconds end, decimal close) =>
        new()
        {
            InstrumentId = new InstrumentId(instrumentId),
            BarType = new BarType("1m"),
            StartTimestamp = new UtcNanoseconds(end.Value - 60_000_000_000L),
            EndTimestamp = end,
            Open = new Price(close - 1),
            High = new Price(close + 1),
            Low = new Price(close - 2),
            Close = new Price(close),
            Volume = new Quantity(1),
            IsClosed = true,
            Source = instrumentId,
        };
}