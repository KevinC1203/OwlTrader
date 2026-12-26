namespace QuantTrading.DataCatalog.Taifex;

using System.IO.Compression;

public static class TaifexDailySalesZipReader
{
    public static byte[] ExtractRptFromZip(Stream zipStream)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.Entries.FirstOrDefault(e =>
            e.FullName.EndsWith(".rpt", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            throw new InvalidDataException("ZIP 檔案中找不到 .rpt 檔案。");
        }

        using var rpt = entry.Open();
        using var ms = new MemoryStream();
        rpt.CopyTo(ms);
        return ms.ToArray();
    }
}