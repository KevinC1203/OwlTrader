namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public sealed record DiscoveredMarketDataSymbol(string StorageSourceId, string InstrumentId);

public sealed record CustomFuturesUnderlyingContract(
    string Code,
    string ExpiryYyyyMm,
    int ExpiryYear,
    int ExpiryMonth);

public static class CustomFuturesUnderlyingMatcher
{
    public static IReadOnlyList<CustomFuturesUnderlyingContract> MatchDiscovered(
        IEnumerable<DiscoveredMarketDataSymbol> discovered,
        SymbolDefinition continuous,
        string dataSourceId,
        string symbolRoot)
    {
        _ = continuous.Exchange;
        var root = symbolRoot.Trim();
        var source = dataSourceId.Trim().ToLowerInvariant();
        var results = new List<CustomFuturesUnderlyingContract>();
        foreach (var row in discovered)
        {
            if (!string.Equals(row.StorageSourceId.Trim().ToLowerInvariant(), source, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parsed = QuoteManagerSymbolParser.Parse(row.InstrumentId);
            if (!parsed.IsFuturesContract || !string.Equals(parsed.SymbolRoot, root, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (parsed.ExpiryYear is null || parsed.ExpiryMonth is null)
            {
                continue;
            }

            var yyyyMm = $"{parsed.ExpiryYear:D4}{parsed.ExpiryMonth:D2}";
            results.Add(new CustomFuturesUnderlyingContract(
                row.InstrumentId.Trim().ToUpperInvariant(),
                yyyyMm,
                parsed.ExpiryYear.Value,
                parsed.ExpiryMonth.Value));
        }

        return results
            .OrderBy(r => r.ExpiryYyyyMm, StringComparer.Ordinal)
            .DistinctBy(r => r.ExpiryYyyyMm, StringComparer.Ordinal)
            .ToList();
    }

    public static IReadOnlyList<string> ComputeMissingExpirations(
        ContinuousFuturesConfig config,
        int minYear,
        int maxYear,
        IReadOnlyList<CustomFuturesUnderlyingContract> present)
    {
        var months = CustomFuturesContractMonths.ResolveMonthNumbers(config);
        var presentSet = present.Select(p => p.ExpiryYyyyMm).ToHashSet(StringComparer.Ordinal);
        var missing = new List<string>();
        for (var y = minYear; y <= maxYear; y++)
        {
            foreach (var m in months)
            {
                var id = $"{y:D4}{m:D2}";
                if (!presentSet.Contains(id))
                {
                    missing.Add(id);
                }
            }
        }

        return missing;
    }
}