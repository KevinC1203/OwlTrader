namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public static class FuturesMonthCodeSchemeResolver
{
    private static readonly HashSet<string> TaiwanRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "TX", "TXF", "MTX", "MXF", "TMF", "TE", "EXF", "TF", "FXF", "ZEF", "ZFF",
    };

    public static FuturesMonthCodeScheme Resolve(
        FuturesMonthCodeScheme configured,
        string? symbolRoot,
        string? exchange = null,
        string? storageSourceId = null)
    {
        if (configured is not FuturesMonthCodeScheme.Auto)
        {
            return configured;
        }

        if (!string.IsNullOrWhiteSpace(storageSourceId))
        {
            var source = storageSourceId.Trim().ToLowerInvariant();
            if (source is "fubon" or "taifex")
            {
                return FuturesMonthCodeScheme.TaifexAToL;
            }
        }

        if (!string.IsNullOrWhiteSpace(exchange)
            && string.Equals(exchange.Trim(), "TAIFEX", StringComparison.OrdinalIgnoreCase))
        {
            return FuturesMonthCodeScheme.TaifexAToL;
        }

        var root = symbolRoot?.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(root) && IsTaiwanRoot(root))
        {
            return FuturesMonthCodeScheme.TaifexAToL;
        }

        return FuturesMonthCodeScheme.CmeFToZ;
    }

    public static bool IsTaiwanRoot(string symbolRoot)
    {
        var root = symbolRoot.Trim().ToUpperInvariant();
        if (TaiwanRoots.Contains(root))
        {
            return true;
        }

        foreach (var known in TaiwanRoots)
        {
            if (root.StartsWith(known, StringComparison.OrdinalIgnoreCase)
                && root.Length > known.Length)
            {
                return true;
            }
        }

        return false;
    }

    public static FuturesMonthCodeScheme ResolveForSymbol(
        string symbolName,
        SymbolDictionaryEntry? dictionaryEntry = null,
        SymbolDefinition? symbolDef = null) =>
        FuturesContractFormatResolver.ResolveForSymbol(symbolName, dictionaryEntry, symbolDef).MonthScheme;
}