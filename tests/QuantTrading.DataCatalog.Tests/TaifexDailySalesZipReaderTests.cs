using System.IO.Compression;
using System.Text;
using QuantTrading.DataCatalog.Taifex;

namespace QuantTrading.DataCatalog.Tests;

public sealed class TaifexDailySalesZipReaderTests
{
    [Fact]
    public void REQ_SymbolSettings_AC38_ZipReader_AcceptsCsvSalesEntry()
    {
        using var zipStream = new MemoryStream();
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("Daily_2026_09_15.csv");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write("20260915,TX,202601,084501,21000,2,0,0,N");
        }

        zipStream.Position = 0;
        var bytes = TaifexDailySalesZipReader.ExtractSalesDataFromZip(zipStream);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("20260915", text, StringComparison.Ordinal);
    }

    [Fact]
    public void REQ_SymbolSettings_AC39_ZipReader_RejectsWhenNoSalesEntry()
    {
        using var zipStream = new MemoryStream();
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("readme.txt").Open().Dispose();
        }

        zipStream.Position = 0;
        var ex = Assert.Throws<InvalidDataException>(
            () => TaifexDailySalesZipReader.ExtractSalesDataFromZip(zipStream));
        Assert.Contains(".csv", ex.Message, StringComparison.Ordinal);
    }
}