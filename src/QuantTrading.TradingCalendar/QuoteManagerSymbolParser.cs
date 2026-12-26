namespace QuantTrading.TradingCalendar;

using System.Globalization;
using System.Text.RegularExpressions;
using QuantTrading.Domain;

/// <summary>
/// MultiCharts QuoteManager-style symbol root and contract month/year parsing.
/// </summary>
public static partial class QuoteManagerSymbolParser
{
    public sealed record ParseResult(
        string SymbolRoot,
        bool IsFuturesContract,
        int? ExpiryYear,
        int? ExpiryMonth,
        string? Suffix);

    public sealed class QuoteManagerSymbolParseOptions
    {
        public int ReferenceYear { get; init; }

        public FuturesMonthCodeScheme MonthScheme { get; init; } = FuturesMonthCodeScheme.Auto;

        public string? SymbolRootHint { get; init; }

        public string? Exchange { get; init; }

        public string? StorageSourceId { get; init; }

        public FuturesYearFormat YearFormat { get; init; } = FuturesYearFormat.Auto;

        public SymbolDictionaryEntry? DictionaryEntry { get; init; }
    }

    private static readonly Dictionary<char, int> CmeLetterMonth = new()
    {
        ['F'] = 1,
        ['G'] = 2,
        ['H'] = 3,
        ['J'] = 4,
        ['K'] = 5,
        ['M'] = 6,
        ['N'] = 7,
        ['Q'] = 8,
        ['U'] = 9,
        ['V'] = 10,
        ['X'] = 11,
        ['Z'] = 12,
    };

    private static readonly Dictionary<char, int> TaifexLetterMonth = new()
    {
        ['A'] = 1,
        ['B'] = 2,
        ['C'] = 3,
        ['D'] = 4,
        ['E'] = 5,
        ['F'] = 6,
        ['G'] = 7,
        ['H'] = 8,
        ['I'] = 9,
        ['J'] = 10,
        ['K'] = 11,
        ['L'] = 12,
    };

    private static readonly Dictionary<string, int> AbbrevMonth = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JAN"] = 1,
        ["FEB"] = 2,
        ["MAR"] = 3,
        ["APR"] = 4,
        ["MAY"] = 5,
        ["JUN"] = 6,
        ["JUL"] = 7,
        ["AUG"] = 8,
        ["SEP"] = 9,
        ["OCT"] = 10,
        ["NOV"] = 11,
        ["DEC"] = 12,
    };

    public static ParseResult Parse(string symbolName, int referenceYear = 0) =>
        Parse(symbolName, new QuoteManagerSymbolParseOptions { ReferenceYear = referenceYear });

    public static ParseResult Parse(string symbolName, QuoteManagerSymbolParseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(symbolName))
        {
            throw new ArgumentException("Symbol name is required.", nameof(symbolName));
        }

        var raw = symbolName.Trim().ToUpperInvariant();
        if (raw.StartsWith('@'))
        {
            raw = raw[1..];
        }

        var dashYyyymm = TryParseRootDashYyyymm(raw);
        if (dashYyyymm is not null)
        {
            return dashYyyymm;
        }

        if (!raw.Contains(' ', StringComparison.Ordinal))
        {
            var tight = TryParseConcatenatedContract(raw, options);
            if (tight is not null)
            {
                return tight;
            }
        }

        var template = TryParseTemplate(raw, options);
        if (template is not null)
        {
            return template;
        }

        return new ParseResult(raw, IsFuturesContract: false, null, null, null);
    }

    private static ParseResult? TryParseConcatenatedContract(string raw, QuoteManagerSymbolParseOptions options)
    {
        var suffix = string.Empty;
        var core = raw;
        var suffixMatch = SuffixPattern().Match(raw);
        if (suffixMatch.Success)
        {
            suffix = suffixMatch.Value;
            core = raw[..^suffix.Length];
        }

        if (core.Length < 3)
        {
            return null;
        }

        if (core.All(char.IsDigit))
        {
            return null;
        }

        var numericTight = TryParseNumericTightContract(core, options, suffix);
        if (numericTight is not null)
        {
            return numericTight;
        }

        if (!TryExtractTrailingYearToken(core, out var yearToken, out var head))
        {
            return null;
        }

        var monthToken = head[^1].ToString();
        var root = head[..^1];
        if (string.IsNullOrEmpty(root) || !root.Any(char.IsLetter))
        {
            return null;
        }

        var scheme = ResolveScheme(options, root);
        if (!TryResolveMonth(monthToken, scheme, out var month))
        {
            return null;
        }

        var yearFormat = ResolveYearFormat(options, root);
        if (!TryResolveYear(yearToken, options.ReferenceYear, yearFormat, out var year))
        {
            return null;
        }

        return new ParseResult(root, true, year, month, string.IsNullOrEmpty(suffix) ? null : suffix);
    }

    public static string InferSymbolRoot(string symbolName) => Parse(symbolName).SymbolRoot;

    private static ParseResult? TryParseRootDashYyyymm(string raw)
    {
        var m = RootDashYyyymmPattern().Match(raw);
        if (!m.Success)
        {
            return null;
        }

        var root = m.Groups["root"].Value;
        var yyyymm = m.Groups["yyyymm"].Value;
        if (!int.TryParse(yyyymm[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(yyyymm[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || month is < 1 or > 12)
        {
            return null;
        }

        return new ParseResult(root, true, year, month, null);
    }

    private static ParseResult? TryParseTemplate(string raw, QuoteManagerSymbolParseOptions options)
    {
        var m = FuturesTemplatePattern().Match(raw);
        if (!m.Success)
        {
            return null;
        }

        var root = m.Groups["root"].Value;
        var monthToken = m.Groups["month"].Value;
        var yearToken = m.Groups["year"].Value;
        var suffix = m.Groups["suffix"].Success ? m.Groups["suffix"].Value : null;
        var scheme = ResolveScheme(options, root);

        if (!TryResolveMonth(monthToken, scheme, out var month))
        {
            return null;
        }

        var yearFormat = ResolveYearFormat(options, root);
        if (!TryResolveYear(yearToken, options.ReferenceYear, yearFormat, out var year))
        {
            return null;
        }

        return new ParseResult(root, true, year, month, suffix);
    }

    private static FuturesMonthCodeScheme ResolveScheme(QuoteManagerSymbolParseOptions options, string parsedRoot)
    {
        if (options.MonthScheme is not FuturesMonthCodeScheme.Auto)
        {
            return options.MonthScheme;
        }

        if (options.DictionaryEntry is not null)
        {
            return FuturesContractFormatResolver.ResolveMonthScheme(
                parsedRoot,
                options.DictionaryEntry);
        }

        return FuturesMonthCodeSchemeResolver.Resolve(
            FuturesMonthCodeScheme.Auto,
            options.SymbolRootHint ?? parsedRoot,
            options.Exchange,
            options.StorageSourceId);
    }

    private static FuturesYearFormat ResolveYearFormat(QuoteManagerSymbolParseOptions options, string parsedRoot)
    {
        if (options.YearFormat is not FuturesYearFormat.Auto)
        {
            return options.YearFormat;
        }

        if (options.DictionaryEntry is not null)
        {
            return FuturesContractFormatResolver.ResolveYearFormat(parsedRoot, options.DictionaryEntry);
        }

        return FuturesContractFormatResolver.ResolveYearFormat(
            parsedRoot,
            exchangeOverride: options.Exchange);
    }

    private static bool TryResolveMonth(string token, FuturesMonthCodeScheme scheme, out int month)
    {
        month = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var t = token.Trim().ToUpperInvariant();

        if (t.Length == 3 && AbbrevMonth.TryGetValue(t, out month))
        {
            return true;
        }

        if (t.Length is 1 or 2
            && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out month)
            && month is >= 1 and <= 12)
        {
            return true;
        }

        if (t.Length != 1)
        {
            return false;
        }

        var letter = t[0];
        return scheme switch
        {
            FuturesMonthCodeScheme.Numeric => false,
            FuturesMonthCodeScheme.TaifexAToL => TaifexLetterMonth.TryGetValue(letter, out month),
            FuturesMonthCodeScheme.CmeFToZ => CmeLetterMonth.TryGetValue(letter, out month),
            FuturesMonthCodeScheme.Auto => false,
            _ => false,
        };
    }

    private static bool TryResolveYear(string token, int referenceYear, FuturesYearFormat format, out int year)
    {
        year = 0;
        if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        year = token.Length switch
        {
            4 => parsed,
            2 => 2000 + parsed,
            1 => ResolveOneDigitYear(parsed, referenceYear),
            _ => 0,
        };
        return year >= 1990 && year <= 2099;
    }

    private static ParseResult? TryParseNumericTightContract(
        string core,
        QuoteManagerSymbolParseOptions options,
        string suffix)
    {
        foreach (var yearLength in new[] { 4, 2, 1 })
        {
            if (core.Length < yearLength + 3)
            {
                continue;
            }

            var yearToken = core[^yearLength..];
            if (!yearToken.All(char.IsDigit))
            {
                continue;
            }

            var head = core[..^yearLength];
            if (head.Length < 3)
            {
                continue;
            }

            var monthToken = head[^2..];
            if (!int.TryParse(monthToken, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
                || month is < 1 or > 12)
            {
                continue;
            }

            var root = head[..^2];
            if (string.IsNullOrEmpty(root) || !root.Any(char.IsLetter))
            {
                continue;
            }

            var scheme = ResolveScheme(options, root);
            if (scheme is not FuturesMonthCodeScheme.Numeric)
            {
                continue;
            }

            var yearFormat = ResolveYearFormat(options, root);
            if (!TryResolveYear(yearToken, options.ReferenceYear, yearFormat, out var year))
            {
                continue;
            }

            return new ParseResult(root, true, year, month, string.IsNullOrEmpty(suffix) ? null : suffix);
        }

        return null;
    }

    /// <summary>Prefer 4-digit years (ESZ2026) before 1-digit broker codes (MXFA7).</summary>
    private static bool TryExtractTrailingYearToken(string core, out string yearToken, out string head)
    {
        yearToken = string.Empty;
        head = string.Empty;
        foreach (var length in new[] { 4, 2, 1 })
        {
            if (core.Length < length + 2)
            {
                continue;
            }

            var candidate = core[^length..];
            if (!candidate.All(char.IsDigit))
            {
                continue;
            }

            yearToken = candidate;
            head = core[..^length];
            return true;
        }

        return false;
    }

    public static ParseResult ParseForDictionary(
        string symbolName,
        SymbolDictionaryEntry dictionaryEntry,
        int referenceYear = 0) =>
        Parse(
            symbolName,
            new QuoteManagerSymbolParseOptions
            {
                ReferenceYear = referenceYear,
                DictionaryEntry = dictionaryEntry,
                SymbolRootHint = dictionaryEntry.SymbolRoot,
                Exchange = dictionaryEntry.Exchange,
                MonthScheme = dictionaryEntry.MonthCodeScheme,
                YearFormat = dictionaryEntry.YearFormat,
            });

    public static int ResolveOneDigitYear(int digit, int referenceYear)
    {
        if (digit is < 0 or > 9)
        {
            throw new ArgumentOutOfRangeException(nameof(digit));
        }

        var refYear = referenceYear > 0 ? referenceYear : DateTime.UtcNow.Year;
        var decade = refYear / 10 * 10;
        var candidate = decade + digit;
        if (candidate < refYear - 5)
        {
            candidate += 10;
        }

        return candidate;
    }

    [GeneratedRegex(@"^(?<root>[A-Z][A-Z0-9]*)-(?<yyyymm>\d{6})$", RegexOptions.CultureInvariant)]
    private static partial Regex RootDashYyyymmPattern();

    [GeneratedRegex(
        @"^(?<root>[A-Z][A-Z0-9]*)\s*(?<month>[A-Z]{3}|\d{1,2}|[FGHJKMNQUVXZ]|[A-L])\s*(?<year>\d{1,4})(?<suffix>(?:[/-][A-Z0-9]{2,}))?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FuturesTemplatePattern();

    [GeneratedRegex(@"(?<suffix>(?:[/-][A-Z0-9]{2,}))$", RegexOptions.CultureInvariant)]
    private static partial Regex SuffixPattern();

}