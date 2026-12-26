namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public readonly record struct FuturesContractFormatRules(
    FuturesMonthCodeScheme MonthScheme,
    FuturesYearFormat YearFormat);

public static class FuturesContractFormatResolver
{
    private static readonly HashSet<string> TaiwanBrokerPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "TXF", "MXF", "TMF", "EXF", "FXF", "ZEF", "ZFF",
    };

    private static readonly HashSet<string> NumericCanonicalRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "TX", "MTX", "TMF", "EX", "FX", "TE", "TF",
    };

    private static readonly HashSet<string> InternationalRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "ES", "NQ", "YM", "RTY", "GC", "SI", "CL", "NG", "6E", "6J", "MES", "MNQ",
    };

    public static FuturesContractFormatRules ResolveForSymbol(
        string symbolName,
        SymbolDictionaryEntry? dictionaryEntry = null,
        SymbolDefinition? symbolDef = null)
    {
        var month = ResolveMonthScheme(symbolName, dictionaryEntry, symbolDef);
        var year = ResolveYearFormat(symbolName, dictionaryEntry, symbolDef);
        return new FuturesContractFormatRules(month, year);
    }

    public static FuturesMonthCodeScheme ResolveMonthScheme(
        string symbolName,
        SymbolDictionaryEntry? dictionaryEntry = null,
        SymbolDefinition? symbolDef = null)
    {
        if (dictionaryEntry is { MonthCodeScheme: var monthScheme }
            && monthScheme is not FuturesMonthCodeScheme.Auto)
        {
            return monthScheme;
        }

        if (symbolDef?.ContinuousConfig?.MonthCodeScheme is { } cfgScheme
            && cfgScheme is not FuturesMonthCodeScheme.Auto)
        {
            return cfgScheme;
        }

        var root = dictionaryEntry?.SymbolRoot
            ?? symbolDef?.SymbolRoot
            ?? TryPeekRoot(symbolName);

        return FuturesMonthCodeSchemeResolver.Resolve(
            FuturesMonthCodeScheme.Auto,
            root,
            dictionaryEntry?.Exchange ?? symbolDef?.Exchange,
            symbolDef?.StorageSourceId);
    }

    public static FuturesYearFormat ResolveYearFormat(
        string symbolName,
        SymbolDictionaryEntry? dictionaryEntry = null,
        SymbolDefinition? symbolDef = null,
        string? exchangeOverride = null)
    {
        if (dictionaryEntry is { YearFormat: var yearFormat }
            && yearFormat is not FuturesYearFormat.Auto)
        {
            return yearFormat;
        }

        var root = dictionaryEntry?.SymbolRoot
            ?? symbolDef?.SymbolRoot
            ?? TryPeekRoot(symbolName)
            ?? symbolName;

        if (!string.IsNullOrWhiteSpace(root))
        {
            var r = root.Trim().ToUpperInvariant();
            if (TaiwanBrokerPrefixes.Contains(r))
            {
                return FuturesYearFormat.OneDigit;
            }

            if (NumericCanonicalRoots.Contains(r))
            {
                return FuturesYearFormat.FourDigit;
            }

            if (InternationalRoots.Contains(r))
            {
                return FuturesYearFormat.TwoDigit;
            }
        }

        return FuturesYearFormat.Auto;
    }

    private static string? TryPeekRoot(string symbolName)
    {
        if (string.IsNullOrWhiteSpace(symbolName))
        {
            return null;
        }

        try
        {
            return QuoteManagerSymbolParser.Parse(
                    symbolName,
                    new QuoteManagerSymbolParser.QuoteManagerSymbolParseOptions
                    {
                        MonthScheme = FuturesMonthCodeScheme.Numeric,
                        YearFormat = FuturesYearFormat.Auto,
                    })
                .SymbolRoot;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}