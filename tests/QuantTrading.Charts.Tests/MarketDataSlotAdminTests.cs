namespace QuantTrading.Charts.Tests;

using QuantTrading.Application;
using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public class MarketDataSlotAdminTests
{
    [Fact]
    public async Task REQ_QuoteManager_AC10_export_and_delete_slot_data()
    {
        var root = Path.Combine(Path.GetTempPath(), "owl-qm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var catalog = new ParquetDataCatalog(new DataCatalogOptions
            {
                RootDirectory = root,
                InstrumentsConfigPath = Path.Combine(root, "instruments.json"),
            });
            var admin = new MarketDataSlotAdminService(catalog);
            var bar = new Bar
            {
                InstrumentId = new InstrumentId("TXFA7"),
                BarType = new BarType("1m"),
                Open = new Price(100),
                High = new Price(101),
                Low = new Price(99),
                Close = new Price(100.5m),
                Volume = new Quantity(10),
                StartTimestamp = new UtcNanoseconds(1_000_000_000L),
                EndTimestamp = new UtcNanoseconds(2_000_000_000L),
                IsClosed = true,
                Source = "test",
            };
            await catalog.MergeBarsAsync(
                [bar],
                bar.InstrumentId,
                bar.BarType,
                "test",
                CancellationToken.None,
                CatalogDataSourceIds.Fubon);

            var csv = await admin.ExportBarsCsvAsync("fubon", "TXFA7", "1m", CancellationToken.None);
            Assert.Contains("start_ns", csv, StringComparison.Ordinal);
            Assert.Contains("100.5", csv, StringComparison.Ordinal);

            var summary = admin.SummarizeSlot("fubon", "TXFA7");
            Assert.Contains("1m", summary.DataRangeLabel, StringComparison.Ordinal);

            await admin.DeleteSlotDataAsync("fubon", "TXFA7", "bar", "1m", CancellationToken.None);
            Assert.Empty(admin.ListSlotDatasets("fubon", "TXFA7"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}