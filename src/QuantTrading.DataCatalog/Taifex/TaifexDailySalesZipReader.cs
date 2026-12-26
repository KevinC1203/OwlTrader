namespace QuantTrading.DataCatalog.Taifex;

using System.IO.Compression;

public static class TaifexDailySalesZipReader
{
    public static byte[] ExtractSalesDataFromZip(Stream zipStream)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.Entries.FirstOrDefault(IsSalesDataEntry);
        if (entry is null)
        {
            throw new InvalidDataException("ZIP 檔案中找不到 .rpt 或 .csv 成交檔案。");
        }

        using var sales = entry.Open();
        using var ms = new MemoryStream();
        sales.CopyTo(ms);
        return ms.ToArray();
    }

    public static byte[] ExtractRptFromZip(Stream zipStream) => ExtractSalesDataFromZip(zipStream);

    private static bool IsSalesDataEntry(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith(".rpt", StringComparison.OrdinalIgnoreCase)
        || entry.FullName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
}