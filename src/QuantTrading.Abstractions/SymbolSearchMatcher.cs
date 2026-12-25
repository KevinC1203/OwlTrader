namespace QuantTrading.Abstractions;

public static class SymbolSearchMatcher
{
    private static readonly (string[] Triggers, string[] Targets)[] AliasGroups =
    [
        (["小台", "小臺"], ["MXF", "MTX", "小型臺指", "小型台指", "小型臺指期貨"]),
        (["微台", "微臺"], ["TMF", "微型臺指", "微型台指", "微型臺指期貨"]),
        (["台指", "臺指", "大台"], ["TXF", "TX", "臺股期貨", "台股期貨", "TX_CONT"]),
        (["電子期"], ["EXF", "ZEF", "TE", "電子期貨", "小型電子", "電子"]),
        (["金融期"], ["FXF", "ZFF", "TF", "金融期貨", "小型金融", "金融"]),
    ];

    public static bool Matches(string? query, string symbol, string? displayName, string? productCode = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var q = query.Trim();
        if (ContainsNormalized(symbol, q)
            || (displayName is not null && ContainsNormalized(displayName, q))
            || (productCode is not null && ContainsNormalized(productCode, q)))
        {
            return true;
        }

        var normalizedQuery = NormalizeTaiwanOrthography(q);
        foreach (var (triggers, targets) in AliasGroups)
        {
            if (!TriggersMatchQuery(triggers, q, normalizedQuery))
            {
                continue;
            }

            if (TargetsMatchSymbol(targets, symbol, displayName, productCode))
            {
                return true;
            }
        }

        return false;
    }

    public static string NormalizeTaiwanOrthography(string value) =>
        value.Replace("台", "臺", StringComparison.Ordinal);

    private static bool TriggersMatchQuery(string[] triggers, string rawQuery, string normalizedQuery)
    {
        foreach (var trigger in triggers)
        {
            var normalizedTrigger = NormalizeTaiwanOrthography(trigger);
            if (ContainsNormalized(rawQuery, trigger)
                || ContainsNormalized(normalizedQuery, normalizedTrigger)
                || normalizedQuery.Contains(normalizedTrigger, StringComparison.OrdinalIgnoreCase)
                || normalizedTrigger.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TargetsMatchSymbol(
        string[] targets,
        string symbol,
        string? displayName,
        string? productCode)
    {
        foreach (var target in targets)
        {
            if (ContainsNormalized(symbol, target)
                || (displayName is not null && ContainsNormalized(displayName, target))
                || (productCode is not null && ContainsNormalized(productCode, target)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsNormalized(string haystack, string needle)
    {
        if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var h = NormalizeTaiwanOrthography(haystack);
        var n = NormalizeTaiwanOrthography(needle);
        return h.Contains(n, StringComparison.OrdinalIgnoreCase);
    }
}