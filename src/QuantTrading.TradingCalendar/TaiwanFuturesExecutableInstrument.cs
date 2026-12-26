namespace QuantTrading.TradingCalendar;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

/// <summary>
/// Normalizes broker month codes and execution aliases to canonical outright ids (e.g. MXFA7 → MTX-202701).
/// </summary>
public static class TaiwanFuturesExecutableInstrument
{
    public static bool TryNormalizeToCanonicalOutright(
        string symbol,
        DateTimeOffset asOfUtc,
        out string canonicalOutright,
        SymbolDefinition? symbolDef = null,
        Func<string, SymbolDictionaryEntry?>? dictionaryLookup = null,
        TaifexInstrumentSpecificationSource? specifications = null)
    {
        canonicalOutright = string.Empty;
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return false;
        }

        var s = symbol.Trim().ToUpperInvariant();
        if (s.Length > 0 && s.All(char.IsDigit))
        {
            canonicalOutright = s;
            return true;
        }

        var dash = s.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && dash < s.Length - 1)
        {
            var tail = s[(dash + 1)..];
            if (tail.Length == 6 && tail.All(char.IsDigit))
            {
                canonicalOutright = s;
                return true;
            }
        }

        if (!IsBrokerMonthContract(s))
        {
            return false;
        }

        SymbolDictionaryEntry? dictEntry = null;
        if (!string.IsNullOrWhiteSpace(symbolDef?.SymbolRoot))
        {
            dictEntry = dictionaryLookup?.Invoke(symbolDef.SymbolRoot);
        }

        var parsed = dictEntry is not null
            ? QuoteManagerSymbolParser.ParseForDictionary(s, dictEntry, asOfUtc.Year)
            : QuoteManagerSymbolParser.Parse(
                s,
                new QuoteManagerSymbolParser.QuoteManagerSymbolParseOptions
                {
                    ReferenceYear = asOfUtc.Year,
                    MonthScheme = FuturesMonthCodeSchemeResolver.ResolveForSymbol(s, dictEntry, symbolDef),
                    YearFormat = FuturesContractFormatResolver.ResolveForSymbol(s, dictEntry, symbolDef).YearFormat,
                    SymbolRootHint = symbolDef?.SymbolRoot,
                    Exchange = symbolDef?.Exchange,
                    StorageSourceId = symbolDef?.StorageSourceId,
                    DictionaryEntry = dictEntry,
                });
        if (!parsed.IsFuturesContract || parsed.ExpiryYear is null or < 1990 || parsed.ExpiryMonth is null or < 1 or > 12)
        {
            return false;
        }

        var expiry = $"{parsed.ExpiryYear:D4}{parsed.ExpiryMonth:D2}";
        if (specifications?.TryMapBrokerReportSymbol(parsed.SymbolRoot, expiry) is { } mapped)
        {
            canonicalOutright = mapped.Value;
            return true;
        }

        var canonicalRoot = ResolveCanonicalProductRoot(parsed.SymbolRoot, symbolDef, dictionaryLookup);
        if (string.IsNullOrWhiteSpace(canonicalRoot))
        {
            return false;
        }

        canonicalOutright = $"{canonicalRoot}-{expiry}";
        return true;
    }

    public static bool IsExplicitCanonicalOutright(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return false;
        }

        var s = symbol.Trim();
        var dash = s.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0 || dash >= s.Length - 1)
        {
            return false;
        }

        var tail = s[(dash + 1)..];
        return tail.Length == 6 && tail.All(char.IsDigit);
    }

    public static bool IsBrokerMonthContract(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length < 3 || !char.IsDigit(code[^1]))
        {
            return false;
        }

        var letter = code[^2];
        if (letter is < 'A' or > 'Z')
        {
            return false;
        }

        var scheme = FuturesMonthCodeSchemeResolver.ResolveForSymbol(code);
        return QuoteManagerSymbolParser.Parse(
            code,
            new QuoteManagerSymbolParser.QuoteManagerSymbolParseOptions
            {
                ReferenceYear = DateTime.UtcNow.Year,
                MonthScheme = scheme,
            }).IsFuturesContract;
    }

    public static bool IsAllDigitStock(string symbol) =>
        !string.IsNullOrWhiteSpace(symbol) && symbol.Trim().All(char.IsDigit);

    public static string? TryCanonicalOutrightToBrokerMonthCode(
        string canonicalOutright,
        Func<string, SymbolDictionaryEntry?>? dictionaryLookup = null,
        TaifexInstrumentSpecificationSource? specifications = null)
    {
        if (!TryParseCanonicalOutright(canonicalOutright, out var product, out var expiry))
        {
            return null;
        }

        if (specifications?.TryGetBrokerMarketDataSymbol(new InstrumentId($"{product}-{expiry}")) is { } md)
        {
            return md;
        }

        var prefix = ResolveBrokerPrefix(product, dictionaryLookup);
        return string.IsNullOrWhiteSpace(prefix)
            ? null
            : TaifexBrokerContractCodec.FormatMarketDataSymbol(prefix, expiry);
    }

    public static bool TryParseCanonicalOutright(string canonicalOutright, out string product, out string expiryYyyyMm)
    {
        product = string.Empty;
        expiryYyyyMm = string.Empty;
        var dash = canonicalOutright.IndexOf('-', StringComparison.Ordinal);
        if (dash <= 0 || dash >= canonicalOutright.Length - 1)
        {
            return false;
        }

        product = canonicalOutright[..dash].Trim().ToUpperInvariant();
        expiryYyyyMm = canonicalOutright[(dash + 1)..].Trim();
        return expiryYyyyMm.Length == 6 && expiryYyyyMm.All(char.IsDigit);
    }

    private static string? ResolveCanonicalProductRoot(
        string parserRoot,
        SymbolDefinition? symbolDef,
        Func<string, SymbolDictionaryEntry?>? dictionaryLookup)
    {
        if (symbolDef?.SymbolRoot is { Length: > 0 } root && !symbolDef.IsContinuous)
        {
            if (!string.Equals(root, parserRoot, StringComparison.OrdinalIgnoreCase))
            {
                return root.ToUpperInvariant();
            }
        }

        if (dictionaryLookup is not null)
        {
            foreach (var entry in EnumerateDictionaryByPrefix(dictionaryLookup, parserRoot))
            {
                return entry.SymbolRoot;
            }
        }

        return parserRoot switch
        {
            "MXF" => "MTX",
            "TXF" => "TX",
            "TMF" => "TMF",
            "EXF" => "EX",
            "FXF" => "FX",
            _ => parserRoot,
        };
    }

    private static string? ResolveBrokerPrefix(string canonicalProduct, Func<string, SymbolDictionaryEntry?>? dictionaryLookup)
    {
        var entry = dictionaryLookup?.Invoke(canonicalProduct);
        if (!string.IsNullOrWhiteSpace(entry?.ContractCodePrefix))
        {
            return entry.ContractCodePrefix;
        }

        return canonicalProduct switch
        {
            "MTX" => "MXF",
            "TX" => "TXF",
            "TMF" => "TMF",
            "EX" => "EXF",
            "FX" => "FXF",
            _ => null,
        };
    }

    private static IEnumerable<SymbolDictionaryEntry> EnumerateDictionaryByPrefix(
        Func<string, SymbolDictionaryEntry?> dictionaryLookup,
        string parserRoot)
    {
        foreach (var root in new[] { parserRoot, "MTX", "TX", "TMF", "EX", "FX", "MXF", "TXF" })
        {
            var entry = dictionaryLookup(root);
            if (entry is not null
                && !string.IsNullOrWhiteSpace(entry.ContractCodePrefix)
                && string.Equals(entry.ContractCodePrefix, parserRoot, StringComparison.OrdinalIgnoreCase))
            {
                yield return entry;
            }
        }
    }
}