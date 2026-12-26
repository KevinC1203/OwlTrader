namespace QuantTrading.Backtest.BarHistorical;

using QuantTrading.Domain;
using QuantTrading.Strategy.Execution;
using QuantTrading.TradingCalendar;

/// <summary>
/// Resolves catalog storage instrument ids for a configured data source entry (product roots vs monthly contracts).
/// </summary>
public static class BarStorageInstrumentResolver
{
    public static IReadOnlyList<string> GetReadCandidates(
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDefinition,
        SymbolDataSourceEntry source,
        SymbolSourceMapping mapping,
        string? segmentExpiryYyyyMm,
        DateTimeOffset asOfUtc,
        Func<string, DateTimeOffset, string?>? resolveFrontMonthOutright)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();

        void Add(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            if (seen.Add(id.Trim()))
            {
                list.Add(id.Trim());
            }
        }

        Add(source.SymbolCode);

        if (source.SourceType == SymbolDataSourceType.LocalTaifexRpt)
        {
            var taifexRoot = ResolveProductRoot(canonicalInstrumentId, canonicalDefinition, source.SymbolCode);
            var taifexExpiry = segmentExpiryYyyyMm
                ?? TryParseExpiryFromOutright(source.SymbolCode)
                ?? TryParseExpiryFromOutright(canonicalInstrumentId)
                ?? ExtractExpiryFromFrontMonth(canonicalInstrumentId, asOfUtc, resolveFrontMonthOutright)
                ?? ExtractExpiryFromFrontMonth(taifexRoot, asOfUtc, resolveFrontMonthOutright);
            if (taifexExpiry is not null && !string.IsNullOrWhiteSpace(taifexRoot))
            {
                Add($"{taifexRoot}-{taifexExpiry}");
            }

            return list;
        }

        var productRoot = ResolveProductRoot(canonicalInstrumentId, canonicalDefinition, source.SymbolCode);
        var expiry = segmentExpiryYyyyMm
            ?? TryParseExpiryFromOutright(source.SymbolCode)
            ?? TryParseExpiryFromOutright(canonicalInstrumentId)
            ?? TryParseExpiryFromBrokerMonth(source.SymbolCode)
            ?? ExtractExpiryFromFrontMonth(canonicalInstrumentId, asOfUtc, resolveFrontMonthOutright)
            ?? ExtractExpiryFromFrontMonth(productRoot, asOfUtc, resolveFrontMonthOutright);

        if (expiry is null)
        {
            return list;
        }

        if (!string.IsNullOrWhiteSpace(productRoot))
        {
            Add($"{productRoot}-{expiry}");
        }

        var brokerPrefix = ResolveBrokerMarketDataPrefix(mapping, source, canonicalDefinition);
        if (!string.IsNullOrWhiteSpace(brokerPrefix))
        {
            if (IsBrokerMonthContract(brokerPrefix))
            {
                Add(brokerPrefix);
            }
            else
            {
                try
                {
                    Add(TaifexBrokerContractCodec.FormatMarketDataSymbol(brokerPrefix, expiry));
                }
                catch (ArgumentException)
                {
                    // ignore invalid prefix/expiry pairs
                }
            }
        }

        return list;
    }

    public static bool IsInstrumentUnderContinuousRoot(
        string instrumentId,
        string rootSymbol,
        SymbolDefinition? continuousDefinition)
    {
        if (string.IsNullOrWhiteSpace(instrumentId) || string.IsNullOrWhiteSpace(rootSymbol))
        {
            return false;
        }

        var id = instrumentId.Trim();
        var root = rootSymbol.Trim();
        if (string.Equals(id, root, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (id.StartsWith($"{root}-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = continuousDefinition?.ContinuousConfig?.ContractCodePrefix;
        if (!string.IsNullOrWhiteSpace(prefix)
            && id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && IsBrokerMonthContract(id))
        {
            return true;
        }

        var mappedProduct = ContinuousContractResolver.MapToProductCode(id);
        return string.Equals(mappedProduct, ContinuousContractResolver.MapToProductCode(root), StringComparison.OrdinalIgnoreCase)
            && (IsBrokerMonthContract(id) || id.Contains('-', StringComparison.Ordinal));
    }

    private static string ResolveProductRoot(
        string canonicalInstrumentId,
        SymbolDefinition? canonicalDefinition,
        string sourceSymbolCode)
    {
        if (canonicalDefinition is { IsContinuous: true, ContinuousConfig.RootSymbol: { Length: > 0 } contRoot })
        {
            return contRoot;
        }

        return ContinuousContractResolver.MapToProductCode(canonicalInstrumentId);
    }

    private static string? ResolveBrokerMarketDataPrefix(
        SymbolSourceMapping mapping,
        SymbolDataSourceEntry source,
        SymbolDefinition? canonicalDefinition)
    {
        if (source.SourceType == SymbolDataSourceType.BrokerFubon)
        {
            var code = source.SymbolCode.Trim();
            return IsBrokerMonthContract(code) ? code : code;
        }

        if (source.SourceType == SymbolDataSourceType.LocalTaifexRpt)
        {
            var fromExternal = mapping.ExternalCodes
                .FirstOrDefault(e => string.Equals(e.SourceId, "fubon", StringComparison.OrdinalIgnoreCase))?.Code;
            if (!string.IsNullOrWhiteSpace(fromExternal))
            {
                return fromExternal.Trim();
            }
        }

        return canonicalDefinition?.ContinuousConfig?.ContractCodePrefix;
    }

    private static string? TryParseExpiryFromOutright(string symbol)
    {
        var dash = symbol.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0 || dash >= symbol.Length - 1)
        {
            return null;
        }

        var tail = symbol[(dash + 1)..];
        return tail.Length == 6 && tail.All(char.IsDigit) ? tail : null;
    }

    private static string? TryParseExpiryFromBrokerMonth(string symbol)
    {
        if (!IsBrokerMonthContract(symbol))
        {
            return null;
        }

        var monthLetter = char.ToUpperInvariant(symbol[^2]);
        const string letters = "ABCDEFGHIJKL";
        var monthIndex = letters.IndexOf(monthLetter);
        if (monthIndex < 0 || !char.IsDigit(symbol[^1]))
        {
            return null;
        }

        var yearDigit = symbol[^1] - '0';
        var nowYear = DateTimeOffset.UtcNow.Year;
        var decade = nowYear / 10 * 10;
        var year = decade + yearDigit;
        if (year < nowYear - 5)
        {
            year += 10;
        }

        return $"{year:D4}{monthIndex + 1:D2}";
    }

    private static string? ExtractExpiryFromFrontMonth(
        string logicalSymbol,
        DateTimeOffset asOfUtc,
        Func<string, DateTimeOffset, string?>? resolveFrontMonthOutright)
    {
        if (resolveFrontMonthOutright is null || string.IsNullOrWhiteSpace(logicalSymbol))
        {
            return null;
        }

        var outright = resolveFrontMonthOutright(logicalSymbol.Trim(), asOfUtc);
        return TryParseExpiryFromOutright(outright ?? string.Empty);
    }

    internal static bool IsBrokerMonthContract(string code)
    {
        if (code.Length < 4)
        {
            return false;
        }

        var c = code[^2];
        return c is >= 'A' and <= 'L' && char.IsDigit(code[^1]);
    }
}