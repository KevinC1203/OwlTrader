namespace QuantTrading.DataCatalog.Storage;

/// <summary>
/// QuoteManager-style local storage source namespaces (lowercase directory names).
/// </summary>
public static class CatalogDataSourceIds
{
    public const string Fubon = "fubon";
    public const string Taifex = "taifex";
    public const string Custom = "custom";

    public static string Normalize(string? sourceId)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            return string.Empty;
        }

        return sourceId.Trim().ToLowerInvariant();
    }

    public static bool IsKnown(string? sourceId)
    {
        var n = Normalize(sourceId);
        return n is Fubon or Taifex or Custom;
    }
}