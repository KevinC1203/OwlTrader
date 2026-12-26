namespace QuantTrading.Abstractions;

public static class SymbolSearchMatcher
{
    /// <summary>TAIFEX product codes in daily sales RPT/CSV vs Fubon broker symbol prefixes.</summary>
    private static readonly Dictionary<string, string[]> TaifexFubonProductAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MTX"] = ["MXF"],
        ["MXF"] = ["MXF"],
        ["TX"] = ["TXF", "FITX"],
        ["TXF"] = ["TXF", "FITX"],
        ["FITX"] = ["TXF", "FITX"],
        ["TE"] = ["EXF"],
        ["EX"] = ["EXF"],
        ["EXF"] = ["EXF"],
        ["TF"] = ["FXF"],
        ["FX"] = ["FXF"],
        ["FXF"] = ["FXF"],
        ["TM"] = ["TMF"],
        ["TMF"] = ["TMF"],
    };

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

        return MatchesTaifexFubonProductCode(q, symbol, productCode);
    }

    private static bool MatchesTaifexFubonProductCode(string query, string symbol, string? productCode)
    {
        if (!TaifexFubonProductAliases.TryGetValue(query.Trim(), out var brokerPrefixes))
        {
            return false;
        }

        foreach (var prefix in brokerPrefixes)
        {
            if (symbol.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (productCode is not null && productCode.Equals(prefix, StringComparison.OrdinalIgnoreCase))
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

    /// <summary>Higher score = stronger match. Only meaningful when <see cref="Matches"/> is true.</summary>
    public static int ComputeMatchScore(string? query, string symbol, string? displayName, string? productCode = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 0;
        }

        var q = query.Trim();
        if (!Matches(q, symbol, displayName, productCode))
        {
            return int.MinValue;
        }

        var qNorm = NormalizeTaiwanOrthography(q);

        if (symbol.Equals(q, StringComparison.OrdinalIgnoreCase))
        {
            return 10_000;
        }

        if (productCode is not null && productCode.Equals(q, StringComparison.OrdinalIgnoreCase))
        {
            return 9_800;
        }

        if (displayName is not null)
        {
            var nameTrim = displayName.Trim();
            var nameNorm = NormalizeTaiwanOrthography(nameTrim);
            if (nameTrim.Equals(q, StringComparison.OrdinalIgnoreCase)
                || nameNorm.Equals(qNorm, StringComparison.OrdinalIgnoreCase))
            {
                return 9_500;
            }
        }

        if (symbol.StartsWith(q, StringComparison.OrdinalIgnoreCase))
        {
            return 7_000 - Math.Min(symbol.Length, 500);
        }

        if (displayName is not null)
        {
            var nameNorm = NormalizeTaiwanOrthography(displayName);
            if (nameNorm.StartsWith(qNorm, StringComparison.OrdinalIgnoreCase))
            {
                return 6_000 - Math.Min(displayName.Length, 500);
            }
        }

        if (ContainsNormalized(symbol, q))
        {
            return 4_000 - Math.Min(symbol.Length, 500);
        }

        if (displayName is not null && ContainsNormalized(displayName, q))
        {
            return 3_000 - Math.Min(displayName.Length, 500);
        }

        return 1_000;
    }
}